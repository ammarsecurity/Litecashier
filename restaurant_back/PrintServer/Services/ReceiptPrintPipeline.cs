using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.Versioning;

namespace PrintServer.Services;

public sealed record PrintOutcome(bool Success, string Message, string Method, long ElapsedMs);

/// <summary>
/// Prints receipt HTML and reports success only once Windows has handed the job to the printer.
///
/// Thermal printers: HTML is rendered by the shared WebView2 and sent as ESC/POS raster (RAW).
/// Generic POS-58/80 drivers put WebView2 / XPS jobs into an Error state while PrintAsync still
/// says "Succeeded", which is why receipts were reported as sent but never came out.
/// Other printers: the Windows driver prints the page.
/// Every job is then followed in the spooler; a job that errors or is never picked up is
/// cancelled, so it cannot block the queue or come out minutes later.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ReceiptPrintPipeline
{
    private static readonly string[] ThermalHints =
    {
        "pos", "thermal", "receipt", "xprinter", "xp-", "gprinter", "rongta", "epson tm", "tm-t",
        "tm-m", "bixolon", "srp-", "star tsp", "tsp1", "sewoo", "zjiang", "zj-", "58mm", "80mm",
        "hprt", "sunmi", "citizen ct", "posiflex", "text only"
    };

    private static readonly string[] DriverOnlyHints =
    {
        "pdf", "xps", "onenote", "fax", "send to", "snagit"
    };

    private readonly ConfigurationService _configService;
    private readonly ReceiptRenderer _renderer;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _printerLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _thermalCache = new(StringComparer.OrdinalIgnoreCase);

    public ReceiptPrintPipeline(ConfigurationService configService, ReceiptRenderer renderer)
    {
        _configService = configService;
        _renderer = renderer;
    }

    public async Task<PrintOutcome> PrintAsync(string html, string? requestedPrinter, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        PrintOutcome Done(bool ok, string message, string method)
        {
            Console.WriteLine($"[print] {(ok ? "OK" : "FAILED")} via {method} in {watch.ElapsedMilliseconds} ms: {message}");
            return new PrintOutcome(ok, message, method, watch.ElapsedMilliseconds);
        }

        if (string.IsNullOrWhiteSpace(html))
            return Done(false, "محتوى الطباعة فارغ", "none");

        var config = _configService.GetConfig();
        var printerName = ResolvePrinterName(requestedPrinter, config.WindowsPrinterName);
        if (string.IsNullOrWhiteSpace(printerName))
            return Done(false, "لم يتم تحديد طابعة ولا توجد طابعة افتراضية في ويندوز", "none");

        var info = Spooler.GetPrinterInfo(printerName);
        if (info == null)
            return Done(false, $"الطابعة «{printerName}» غير موجودة في ويندوز — تأكد من الاسم في إعدادات الطابعات", "none");

        printerName = info.Name;
        var blocker = Spooler.DescribePrinterProblem(info);
        if (blocker != null)
            return Done(false, blocker, "none");

        html = ReceiptPrintStyles.EnsureFullDocument(html);
        var useRaster = ShouldUseRaster(info, config);
        var widthDots = ResolveWidthDots(printerName, config);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(config.JobTimeoutSeconds, 3, 120));

        var printerLock = _printerLocks.GetOrAdd(printerName, _ => new SemaphoreSlim(1, 1));
        await printerLock.WaitAsync(ct);
        try
        {
            Spooler.ClearBlockingJobs(printerName);

            if (!_renderer.IsAvailable)
            {
                Console.WriteLine($"[print] WebView2 unavailable ({_renderer.StartError}); using legacy printing");
                return LegacyPrint(html, printerName)
                    ? Done(true, "تمت الطباعة", "legacy")
                    : Done(false, "مكوّن WebView2 غير مثبت على هذا الجهاز — أعد تشغيل مثبّت البرنامج", "legacy");
            }

            if (useRaster)
            {
                using var bitmap = await _renderer.RenderAsync(html, widthDots, ct);
                Console.WriteLine($"[print] rendered {bitmap.Width}x{bitmap.Height} for '{printerName}' in {watch.ElapsedMilliseconds} ms");
                if (!ReceiptRaster.HasInk(bitmap))
                    return Done(false, "تعذّر تجهيز صورة الإيصال (الصفحة فارغة)", "raster");

                var payload = ReceiptRaster.BuildEscPos(bitmap);
                uint jobId;
                try
                {
                    jobId = Spooler.SendRaw(printerName, payload, $"{Spooler.JobPrefix} Receipt");
                }
                catch (Win32Exception ex)
                {
                    // e.g. a v4 / XPS-only driver that does not accept RAW data.
                    Console.WriteLine($"[print] RAW not accepted by '{printerName}' ({ex.Message}); printing the image through the driver");
                    var before = SnapshotIds(printerName);
                    if (!PrintBitmapWithDriver(bitmap, printerName))
                        return Done(false, "الطابعة لم تقبل أمر الطباعة", "gdi");
                    var gdiResult = await WaitForNewJobsAsync(printerName, before, timeout, ct);
                    return Done(gdiResult.Ok, gdiResult.Message, "gdi");
                }

                var result = await WaitForJobAsync(printerName, jobId, timeout, ct);
                return Done(result.Ok, result.Message, "escpos");
            }

            var beforeDriver = SnapshotIds(printerName);
            if (!await _renderer.PrintWithDriverAsync(html, printerName, ct))
                return Done(false, "تعذّر إرسال الإيصال إلى تعريف الطابعة", "driver");

            var driverResult = await WaitForNewJobsAsync(printerName, beforeDriver, timeout, ct, cancelIfNotPickedUp: false);
            return Done(driverResult.Ok, driverResult.Message, "driver");
        }
        catch (OperationCanceledException)
        {
            return Done(false, "أُلغي أمر الطباعة", useRaster ? "escpos" : "driver");
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);            if (!_renderer.IsAvailable)
            {
                return LegacyPrint(html, printerName)
                    ? Done(true, "تمت الطباعة", "legacy")
                    : Done(false, "مكوّن WebView2 غير مثبت على هذا الجهاز — أعد تشغيل مثبّت البرنامج", "legacy");
            }
            return Done(false, $"خطأ في خادم الطباعة: {ex.Message}", useRaster ? "escpos" : "driver");
        }
        finally
        {
            printerLock.Release();
        }
    }

    private sealed record JobResult(bool Ok, string Message);

    /// <summary>Follows one job until the printer has taken it, it fails, or the timeout passes.</summary>
    /// <param name="cancelIfNotPickedUp">
    /// Thermal receipts: a job the printer has not taken within the timeout is cancelled and reported
    /// as failed, so it cannot come out minutes later. Office printers may legitimately queue longer,
    /// so there a still-queued job is left alone and reported as sent.
    /// </param>
    private static async Task<JobResult> WaitForJobAsync(string printerName, uint jobId, TimeSpan timeout, CancellationToken ct, bool cancelIfNotPickedUp = true)
    {
        var deadline = DateTime.UtcNow + timeout;
        var last = new Spooler.JobCheck(Spooler.JobState.Queued, 0);
        while (DateTime.UtcNow < deadline)
        {
            last = Spooler.CheckJob(printerName, jobId);
            switch (last.State)
            {
                case Spooler.JobState.Done:
                    return new JobResult(true, "تمت الطباعة");
                case Spooler.JobState.Failed:
                    Spooler.DeleteJob(printerName, jobId);
                    return new JobResult(false, Spooler.DescribeJobFailure(last.Status));
            }

            await Task.Delay(80, ct);
        }

        if (last.State == Spooler.JobState.Printing)
        {
            // Data is flowing to the device (a long receipt on a slow printer).
            return new JobResult(true, "تمت الطباعة");
        }

        if (!cancelIfNotPickedUp)
            return new JobResult(true, "أُرسل الإيصال إلى قائمة انتظار الطابعة");

        Spooler.DeleteJob(printerName, jobId);
        var info = Spooler.GetPrinterInfo(printerName);
        var reason = info == null ? null : Spooler.DescribePrinterStatus(info.Status);
        return new JobResult(false,
            reason ?? $"الطابعة لم تستلم أمر الطباعة خلال {timeout.TotalSeconds:0} ثانية — تحقق من توصيلها وتشغيلها");
    }

    private static async Task<JobResult> WaitForNewJobsAsync(string printerName, HashSet<uint> before, TimeSpan timeout, CancellationToken ct, bool cancelIfNotPickedUp = true)
    {
        // The driver path does not hand back a job id: find the job(s) it created.
        var appearDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        List<uint> created;
        do
        {
            created = Spooler.EnumerateJobs(printerName)
                .Where(j => !before.Contains(j.JobId))
                .Select(j => j.JobId)
                .ToList();
            if (created.Count > 0)
                break;
            await Task.Delay(80, ct);
        } while (DateTime.UtcNow < appearDeadline);

        if (created.Count == 0)
        {
            // Already printed and removed before we looked.
            return new JobResult(true, "تمت الطباعة");
        }

        foreach (var jobId in created)
        {
            var result = await WaitForJobAsync(printerName, jobId, timeout, ct, cancelIfNotPickedUp);
            if (!result.Ok)
                return result;
        }

        return new JobResult(true, "تمت الطباعة");
    }

    private static HashSet<uint> SnapshotIds(string printerName) =>
        Spooler.EnumerateJobs(printerName).Select(j => j.JobId).ToHashSet();

    private static string? ResolvePrinterName(string? requested, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return requested.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        try
        {
            var name = new PrinterSettings().PrinterName;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    private bool ShouldUseRaster(Spooler.PrinterInfo info, Models.PrinterConfig config)
    {
        var mode = config.PrinterModes != null
                   && config.PrinterModes.FirstOrDefault(p => string.Equals(p.Key, info.Name, StringComparison.OrdinalIgnoreCase)) is { Value: { } perPrinter }
            ? perPrinter
            : config.PrintMode;

        switch ((mode ?? "auto").Trim().ToLowerInvariant())
        {
            case "raster":
            case "escpos":
                return true;
            case "driver":
                return false;
        }

        return _thermalCache.GetOrAdd(info.Name, _ => DetectThermal(info));
    }

    private static bool DetectThermal(Spooler.PrinterInfo info)
    {
        var text = $"{info.Name} {info.Driver} {info.Port}".ToLowerInvariant();
        if (DriverOnlyHints.Any(text.Contains))
        {
            Console.WriteLine($"[print] '{info.Name}' (driver '{info.Driver}') → Windows driver");
            return false;
        }

        if (ThermalHints.Any(text.Contains))
        {
            Console.WriteLine($"[print] '{info.Name}' (driver '{info.Driver}', port '{info.Port}') → thermal, ESC/POS raster");
            return true;
        }

        // Unknown name: roll-paper drivers only offer narrow paper sizes.
        try
        {
            var task = Task.Run(() =>
            {
                var sizes = new PrinterSettings { PrinterName = info.Name }.PaperSizes.Cast<PaperSize>().ToList();
                return sizes.Count > 0 && sizes.All(s => s.Width <= 330);
            });
            var narrow = task.Wait(TimeSpan.FromSeconds(3)) && task.Result;
            Console.WriteLine($"[print] '{info.Name}' (driver '{info.Driver}') → {(narrow ? "thermal (narrow paper), ESC/POS raster" : "Windows driver")}");
            return narrow;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[print] paper size check failed for '{info.Name}': {ex.Message}");
            return false;
        }
    }

    private static int ResolveWidthDots(string printerName, Models.PrinterConfig config)
    {
        var width = config.PaperWidthDots;
        if (config.PrinterWidthDots != null)
        {
            foreach (var pair in config.PrinterWidthDots)
            {
                if (string.Equals(pair.Key, printerName, StringComparison.OrdinalIgnoreCase))
                    width = pair.Value;
            }
        }

        // Whole bytes per row; anything outside 200..832 dots is a typo.
        width = Math.Clamp(width, 200, 832);
        return width - width % 8;
    }

    private static bool PrintBitmapWithDriver(Bitmap bitmap, string printerName)
    {
        try
        {
            using var doc = new PrintDocument();
            doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
                return false;

            doc.DocumentName = $"{Spooler.JobPrefix} Receipt";
            doc.PrintController = new StandardPrintController();
            doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            var widthHundredths = 283;
            var heightHundredths = Math.Max(100, (int)Math.Ceiling(bitmap.Height * widthHundredths / (double)bitmap.Width));
            doc.DefaultPageSettings.PaperSize = new PaperSize("Receipt", widthHundredths, heightHundredths);
            doc.PrintPage += (_, e) =>
            {
                e.Graphics?.DrawImage(bitmap, new Rectangle(0, 0, widthHundredths, heightHundredths));
                e.HasMorePages = false;
            };
            doc.Print();
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[print] GDI bitmap print failed: {ex.Message}");
            return false;
        }
    }

    private static bool LegacyPrint(string html, string printerName)
    {
        try
        {
            return WebBrowserReceiptPrinter.TryPrint(html, printerName);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[print] legacy print failed: {ex.Message}");
            return false;
        }
    }
}
