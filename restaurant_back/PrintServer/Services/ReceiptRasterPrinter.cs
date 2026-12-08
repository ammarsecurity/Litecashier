using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PrintServer.Services;

/// <summary>
/// POS-80 and similar thermal drivers reject WebView2 HTML jobs (spooler status Error)
/// while PrintAsync still returns Succeeded. Render the receipt and send ESC/POS raster.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ReceiptRasterPrinter
{
    private const int TargetWidthDots = 576;

    public static bool TryPrint(string html, string printerName, int timeoutMs = 60000)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(printerName))
            return false;

        bool? success = null;
        using var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                try { Application.EnableVisualStyles(); } catch { /* already enabled */ }
                try { Application.SetCompatibleTextRenderingDefault(false); } catch { /* already set */ }

                var form = new CaptureForm(html, png =>
                {
                    try
                    {
                        success = png != null && png.Length > 100 && PrintPng(png, printerName);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"ESC/POS raster error: {ex.Message}");
                        success = false;
                    }

                    if (!done.IsSet)
                        done.Set();
                });

                Application.Run(form);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Raster capture thread error: {ex.Message}");
                success = false;
                done.Set();
            }
        })
        {
            IsBackground = false
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (!done.Wait(timeoutMs))
        {
            Console.WriteLine("ERROR: ESC/POS raster capture timed out");
            return false;
        }

        return success == true;
    }

    private static bool PrintPng(byte[] png, string printerName)
    {
        using var source = new Bitmap(new MemoryStream(png));
        using var scaled = ScaleToWidth(source, TargetWidthDots);
        if (!HasInk(scaled))
        {
            Console.WriteLine("ERROR: Captured receipt image is blank");
            return false;
        }

        using var cropped = CropToInk(scaled);
        var payload = BuildEscPosRaster(cropped);
        Console.WriteLine($"Sending ESC/POS raster to '{printerName}' ({cropped.Width}x{cropped.Height}, {payload.Length} bytes)");
        var beforeRaw = RawPrinterHelper.SnapshotJobIds(printerName);
        if (RawPrinterHelper.SendBytesToPrinter(printerName, payload, "LiteCashier Receipt")
            && RawPrinterHelper.WaitUntilNewJobAccepted(printerName, beforeRaw))
            return true;

        Console.WriteLine("RAW print was rejected by the spooler, trying GDI bitmap");
        RawPrinterHelper.DeleteStuckHtmlJobs(printerName);
        var beforeGdi = RawPrinterHelper.SnapshotJobIds(printerName);
        if (PrintBitmapGdi(cropped, printerName)
            && RawPrinterHelper.WaitUntilNewJobAccepted(printerName, beforeGdi))
            return true;

        RawPrinterHelper.DeleteStuckHtmlJobs(printerName);
        Console.WriteLine("ERROR: Printer rejected the job. Check that the USB printer is connected and online.");
        return false;
    }

    private static bool PrintBitmapGdi(Bitmap bitmap, string printerName)
    {
        try
        {
            using var doc = new PrintDocument();
            doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
            {
                Console.WriteLine($"GDI printer is not valid: {printerName}");
                return false;
            }

            doc.DocumentName = "LiteCashier Receipt";
            var heightHi = Math.Max(200, (int)Math.Ceiling(bitmap.Height / (double)TargetWidthDots * 315));
            doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            doc.DefaultPageSettings.PaperSize = new PaperSize("POS80", 315, heightHi);
            doc.PrintPage += (_, e) =>
            {
                var bounds = e.MarginBounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    bounds = e.PageBounds;
                e.Graphics?.DrawImage(bitmap, bounds);
                e.HasMorePages = false;
            };
            doc.Print();
            Console.WriteLine("GDI bitmap print submitted");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"GDI bitmap print failed: {ex.Message}");
            return false;
        }
    }

    private static Bitmap ScaleToWidth(Bitmap source, int width)
    {
        var height = Math.Max(1, (int)Math.Round(source.Height * (width / (double)Math.Max(1, source.Width))));
        var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(scaled);
        graphics.Clear(Color.White);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        graphics.DrawImage(source, new Rectangle(0, 0, width, height));
        return scaled;
    }

    private static bool HasInk(Bitmap bitmap)
    {
        var dark = 0;
        var stepX = 3;
        var stepY = 3;
        for (var y = 0; y < bitmap.Height; y += stepY)
        {
            for (var x = 0; x < bitmap.Width; x += stepX)
            {
                var pixel = bitmap.GetPixel(x, y);
                var lum = (pixel.R * 299 + pixel.G * 587 + pixel.B * 114) / 1000;
                if (lum < 170)
                    dark++;
            }
        }

        return dark >= 8;
    }

    private static Bitmap CropToInk(Bitmap bitmap)
    {
        var top = 0;
        var bottom = bitmap.Height - 1;
        var foundTop = false;
        for (var y = 0; y < bitmap.Height && !foundTop; y++)
        {
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                if (IsDark(bitmap.GetPixel(x, y)))
                {
                    top = Math.Max(0, y - 12);
                    foundTop = true;
                    break;
                }
            }
        }

        for (var y = bitmap.Height - 1; y >= top; y--)
        {
            var rowDark = false;
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                if (IsDark(bitmap.GetPixel(x, y)))
                {
                    rowDark = true;
                    break;
                }
            }

            if (rowDark)
            {
                bottom = Math.Min(bitmap.Height - 1, y + 36);
                break;
            }
        }

        var height = Math.Max(1, bottom - top + 1);
        var cropped = new Bitmap(bitmap.Width, height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(cropped);
        graphics.Clear(Color.White);
        graphics.DrawImage(bitmap, new Rectangle(0, 0, bitmap.Width, height), new Rectangle(0, top, bitmap.Width, height), GraphicsUnit.Pixel);
        return cropped;
    }

    private static bool IsDark(Color pixel)
    {
        var lum = (pixel.R * 299 + pixel.G * 587 + pixel.B * 114) / 1000;
        return lum < 170;
    }

    private static byte[] BuildEscPosRaster(Bitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var bytesPerRow = (width + 7) / 8;
        var data = new List<byte>(height * bytesPerRow + 64);
        data.AddRange(new byte[] { 0x1B, 0x40 });
        data.AddRange(new byte[] { 0x1B, 0x61, 0x00 });

        var rect = new Rectangle(0, 0, width, height);
        var locked = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            const int bandRows = 128;
            var stride = locked.Stride;
            var raw = new byte[stride * height];
            Marshal.Copy(locked.Scan0, raw, 0, raw.Length);

            for (var y0 = 0; y0 < height; y0 += bandRows)
            {
                var rows = Math.Min(bandRows, height - y0);
                data.Add(0x1D);
                data.Add(0x76);
                data.Add(0x30);
                data.Add(0x00);
                data.Add((byte)(bytesPerRow & 0xFF));
                data.Add((byte)((bytesPerRow >> 8) & 0xFF));
                data.Add((byte)(rows & 0xFF));
                data.Add((byte)((rows >> 8) & 0xFF));

                for (var y = 0; y < rows; y++)
                {
                    var row = (y0 + y) * stride;
                    for (var xByte = 0; xByte < bytesPerRow; xByte++)
                    {
                        byte packed = 0;
                        for (var bit = 0; bit < 8; bit++)
                        {
                            var x = xByte * 8 + bit;
                            if (x >= width)
                                continue;

                            var offset = row + (x * 4);
                            var b = raw[offset];
                            var g = raw[offset + 1];
                            var r = raw[offset + 2];
                            var lum = (r * 299 + g * 587 + b * 114) / 1000;
                            if (lum < 170)
                                packed |= (byte)(0x80 >> bit);
                        }

                        data.Add(packed);
                    }
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }

        data.AddRange(new byte[] { 0x0A, 0x0A, 0x0A, 0x0A });
        data.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 });
        return data.ToArray();
    }

    private sealed class CaptureForm : Form
    {
        private readonly string _html;
        private readonly Action<byte[]?> _onComplete;
        private WebView2Host? _host;
        private bool _started;

        public CaptureForm(string html, Action<byte[]?> onComplete)
        {
            _html = html;
            _onComplete = onComplete;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-2400, -2400);
            ClientSize = new Size(576, 900);
            Opacity = 1;
            BackColor = Color.White;
        }

        protected override bool ShowWithoutActivation => true;

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_started)
                return;
            _started = true;

            try
            {
                _host = new WebView2Host { Dock = DockStyle.Fill };
                Controls.Add(_host);

                var userDataFolder = Path.Combine(
                    Path.GetTempPath(),
                    "LitecashierPrintServer",
                    "WebView2");

                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(
                    browserExecutableFolder: null,
                    userDataFolder: userDataFolder);
                await _host.EnsureCoreWebView2Async(env);
                _host.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                await _host.CoreWebView2.CallDevToolsProtocolMethodAsync(
                    "Emulation.setDeviceMetricsOverride",
                    "{\"width\":576,\"height\":1400,\"deviceScaleFactor\":2,\"mobile\":false}");

                var html = InjectCaptureLayout(_html);
                _host.CoreWebView2.NavigateToString(html);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Raster WebView2 init error: {ex.Message}");
                Finish(null);
            }
        }

        private async void OnNavigationCompleted(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!e.IsSuccess || _host?.CoreWebView2 == null)
            {
                Console.WriteLine($"Raster navigation failed: {e.WebErrorStatus}");
                Finish(null);
                return;
            }

            try
            {
                await Task.Delay(700);
                var heightRaw = await _host.CoreWebView2.ExecuteScriptAsync(
                    "(function(){var b=document.body,d=document.documentElement;return Math.max(b?b.scrollHeight:0,d?d.scrollHeight:0,200);})()");
                var height = 800;
                if (int.TryParse(heightRaw?.Trim().Trim('"'), out var parsed))
                    height = Math.Clamp(parsed + 24, 200, 5000);

                // Off-screen windows composite as blank. Capture the Chromium surface instead.
                var metrics = "{\"width\":576,\"height\":" + height + ",\"deviceScaleFactor\":2,\"mobile\":false}";
                await _host.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", metrics);
                await Task.Delay(200);
                var shot = await _host.CoreWebView2.CallDevToolsProtocolMethodAsync(
                    "Page.captureScreenshot",
                    "{\"format\":\"png\",\"captureBeyondViewport\":true,\"fromSurface\":false}");
                var base64 = System.Text.Json.JsonDocument.Parse(shot).RootElement.GetProperty("data").GetString();
                var png = string.IsNullOrEmpty(base64) ? null : Convert.FromBase64String(base64);
                Console.WriteLine($"Captured receipt PNG ({png?.Length ?? 0} bytes, height={height})");
                Finish(png);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Raster capture failed: {ex.Message}");
                Finish(null);
            }
        }

        private static string InjectCaptureLayout(string html)
        {
            const string style = "<style id=\"lc-raster\">html,body{width:576px !important;max-width:576px !important;margin:0 !important;background:#fff !important;}</style>";
            var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            if (head >= 0)
                return html.Insert(head, style);
            return style + html;
        }

        private void Finish(byte[]? png)
        {
            if (IsDisposed)
                return;

            try
            {
                _onComplete(png);
            }
            finally
            {
                BeginInvoke(() =>
                {
                    Close();
                    Application.ExitThread();
                });
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _host?.Dispose();
        }
    }

    /// <summary>WinForms WebView2 without taking a static dependency name clash in this file.</summary>
    private sealed class WebView2Host : Microsoft.Web.WebView2.WinForms.WebView2
    {
    }
}
