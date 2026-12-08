using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PrintServer.Services;

/// <summary>
/// One WebView2 kept alive for the whole process on its own STA thread.
/// Creating a WebView2 per print costs seconds (new browser processes every time);
/// reusing it makes a render take a few hundred milliseconds.
/// Calls are serialized: a single page is loaded at a time.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ReceiptRenderer : IDisposable
{
    /// <summary>Receipt CSS lays the body out at 72mm (the printable width of 80mm paper).</summary>
    private const double LayoutWidthCss = 72 * 96 / 25.4;
    private const int NavigationTimeoutMs = 15000;
    private const int MaxNavigateToStringChars = 1_500_000;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _startLock = new();
    private HostForm? _form;
    private Thread? _thread;
    private string? _startError;

    public bool IsAvailable => _startError == null;
    public string? StartError => _startError;

    /// <summary>Starts the UI thread and the browser. Safe to call more than once.</summary>
    public void Start()
    {
        lock (_startLock)
        {
            if (_thread != null)
                return;

            var created = new ManualResetEventSlim(false);
            _thread = new Thread(() =>
            {
                try
                {
                    _form = new HostForm();
                    // Force the handle so BeginInvoke works before the message loop starts.
                    _ = _form.Handle;
                    created.Set();
                    Application.Run(_form);
                }
                catch (Exception ex)
                {
                    _startError = ex.Message;
                    Console.WriteLine($"Receipt renderer thread stopped: {ex.Message}");
                    created.Set();
                }
            })
            {
                IsBackground = true,
                Name = "ReceiptRenderer"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            created.Wait(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>Creates the browser and preloads the receipt font, so the first real print is fast.</summary>
    public async Task WarmUpAsync()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var bitmap = await RenderAsync(
                "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
                "<link rel=\"stylesheet\" href=\"http://127.0.0.1:5000/fonts/cairo.css\"></head>" +
                "<body style=\"font-family:Cairo;width:72mm\">تهيئة الطباعة</body></html>",
                576,
                CancellationToken.None);
            Console.WriteLine($"Receipt renderer ready in {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Receipt renderer warm-up failed: {ex.Message}");
        }
    }

    /// <summary>Renders the HTML to a bitmap exactly <paramref name="widthDots"/> pixels wide.</summary>
    public Task<Bitmap> RenderAsync(string html, int widthDots, CancellationToken ct)
    {
        return RunOnUiAsync(async form =>
        {
            var webView = await form.EnsureWebViewAsync();
            await NavigateAsync(webView, html, ct);
            await WaitForFontsAndImagesAsync(webView, ct);

            var scale = widthDots / LayoutWidthCss;
            var cssWidth = (int)Math.Ceiling(LayoutWidthCss);

            await SetViewportAsync(webView, cssWidth, 400, scale);
            var heightRaw = await webView.CoreWebView2.ExecuteScriptAsync(
                "(function(){var b=document.body,d=document.documentElement;" +
                "var r=b?b.getBoundingClientRect().bottom:0;" +
                "return Math.ceil(Math.max(b?b.scrollHeight:0,d?d.scrollHeight:0,r,50));})()");
            var cssHeight = int.TryParse(heightRaw.Trim('"'), out var h) ? Math.Clamp(h + 8, 50, 6000) : 1200;

            await SetViewportAsync(webView, cssWidth, cssHeight, scale);
            var png = await CaptureAsync(webView, cssWidth, cssHeight, fromSurface: true, ct);
            var bitmap = DecodeToWidth(png, widthDots);
            if (!ReceiptRaster.HasInk(bitmap))
            {
                // Some GPUs return an empty surface for windows that are not on screen.
                bitmap.Dispose();
                png = await CaptureAsync(webView, cssWidth, cssHeight, fromSurface: false, ct);
                bitmap = DecodeToWidth(png, widthDots);
            }

            return bitmap;
        }, ct);
    }

    /// <summary>Prints through the Windows driver (A4 / office printers).</summary>
    public Task<bool> PrintWithDriverAsync(string html, string printerName, CancellationToken ct)
    {
        return RunOnUiAsync(async form =>
        {
            var webView = await form.EnsureWebViewAsync();
            await NavigateAsync(webView, html, ct);
            await WaitForFontsAndImagesAsync(webView, ct);
            await webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");

            var settings = webView.CoreWebView2.Environment.CreatePrintSettings();
            settings.PrinterName = printerName;
            settings.ShouldPrintBackgrounds = true;
            settings.ShouldPrintHeaderAndFooter = false;
            settings.MarginTop = 0.08;
            settings.MarginBottom = 0.08;
            settings.MarginLeft = 0.16;
            settings.MarginRight = 0.12;
            settings.PageWidth = 2.83;
            settings.PageHeight = 11;

            var status = await webView.CoreWebView2.PrintAsync(settings);
            Console.WriteLine($"WebView2 PrintAsync status: {status}");
            return status == CoreWebView2PrintStatus.Succeeded;
        }, ct);
    }

    private async Task<T> RunOnUiAsync<T>(Func<HostForm, Task<T>> operation, CancellationToken ct)
    {
        Start();
        var form = _form ?? throw new InvalidOperationException(_startError ?? "Receipt renderer did not start");

        await _gate.WaitAsync(ct);
        try
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            form.BeginInvoke(new Action(async () =>
            {
                try
                {
                    tcs.TrySetResult(await operation(form));
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));

            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            try
            {
                return await tcs.Task;
            }
            catch (WebView2RuntimeNotFoundException ex)
            {
                _startError = ex.Message;
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task NavigateAsync(WebView2 webView, string html, CancellationToken ct)
    {
        var core = webView.CoreWebView2;
        var done = new TaskCompletionSource<CoreWebView2WebErrorStatus?>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) =>
            done.TrySetResult(e.IsSuccess ? null : e.WebErrorStatus);

        core.NavigationCompleted += OnCompleted;
        string? tempFile = null;
        try
        {
            if (html.Length <= MaxNavigateToStringChars)
            {
                core.NavigateToString(html);
            }
            else
            {
                // NavigateToString is capped at 2 MB (big base64 logos).
                tempFile = Path.Combine(Path.GetTempPath(), $"lr_receipt_{Guid.NewGuid():N}.html");
                await File.WriteAllTextAsync(tempFile, html, System.Text.Encoding.UTF8, ct);
                core.Navigate(new Uri(tempFile).AbsoluteUri);
            }

            var finished = await Task.WhenAny(done.Task, Task.Delay(NavigationTimeoutMs, ct));
            if (finished != done.Task)
                throw new TimeoutException("Receipt page did not load in time");

            var error = await done.Task;
            if (error != null)
                throw new InvalidOperationException($"Receipt page failed to load: {error}");
        }
        finally
        {
            core.NavigationCompleted -= OnCompleted;
            if (tempFile != null)
            {
                try { File.Delete(tempFile); } catch { /* best effort */ }
            }
        }
    }

    /// <summary>Waits until web fonts and images are ready (no fixed sleeps), capped at 3 seconds.</summary>
    private static async Task WaitForFontsAndImagesAsync(WebView2 webView, CancellationToken ct)
    {
        const string probe =
            "(function(){if(document.readyState!=='complete')return false;" +
            "if(document.fonts&&document.fonts.status!=='loaded')return false;" +
            "for(var i=0;i<document.images.length;i++){if(!document.images[i].complete)return false;}" +
            "return true;})()";

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (await webView.CoreWebView2.ExecuteScriptAsync(probe) == "true")
                return;
            await Task.Delay(40, ct);
        }

        Console.WriteLine("WARNING: fonts/images still loading after 3s — rendering anyway");
    }

    private static Task SetViewportAsync(WebView2 webView, int width, int height, double scale)
    {
        var metrics = JsonSerializer.Serialize(new
        {
            width,
            height,
            deviceScaleFactor = scale,
            mobile = false
        });
        return webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", metrics);
    }

    private static async Task<byte[]> CaptureAsync(WebView2 webView, int width, int height, bool fromSurface, CancellationToken ct)
    {
        var args = JsonSerializer.Serialize(new
        {
            format = "png",
            fromSurface,
            captureBeyondViewport = true,
            clip = new { x = 0, y = 0, width, height, scale = 1 }
        });

        var capture = webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", args);
        var finished = await Task.WhenAny(capture, Task.Delay(8000, ct));
        if (finished != capture)
            throw new TimeoutException("Receipt screenshot timed out");

        using var doc = JsonDocument.Parse(await capture);
        var base64 = doc.RootElement.GetProperty("data").GetString();
        if (string.IsNullOrEmpty(base64))
            throw new InvalidOperationException("Empty receipt screenshot");
        return Convert.FromBase64String(base64);
    }

    private static Bitmap DecodeToWidth(byte[] png, int widthDots)
    {
        using var stream = new MemoryStream(png);
        using var decoded = new Bitmap(stream);
        var height = Math.Max(1, (int)Math.Round(decoded.Height * (widthDots / (double)decoded.Width)));
        var output = new Bitmap(widthDots, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(output);
        g.Clear(Color.White);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(decoded, new Rectangle(0, 0, widthDots, height));
        return output;
    }

    public void Dispose()
    {
        var form = _form;
        if (form == null || form.IsDisposed)
            return;
        try
        {
            form.BeginInvoke(new Action(() =>
            {
                form.Close();
                Application.ExitThread();
            }));
        }
        catch
        {
            // Already gone.
        }
    }

    /// <summary>Invisible, never-activated window that hosts the WebView2.</summary>
    private sealed class HostForm : Form
    {
        private WebView2? _webView;
        private CoreWebView2Environment? _environment;
        private bool _needsRecreate;

        public HostForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-6000, -6000);
            ClientSize = new Size(300, 600);
            BackColor = Color.White;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WsExToolWindow = 0x80;
                const int WsExNoActivate = 0x08000000;
                var cp = base.CreateParams;
                cp.ExStyle |= WsExToolWindow | WsExNoActivate;
                return cp;
            }
        }

        public async Task<WebView2> EnsureWebViewAsync()
        {
            if (_webView?.CoreWebView2 != null && !_needsRecreate)
                return _webView;

            if (_webView != null)
            {
                Console.WriteLine("Recreating WebView2 after a browser process failure");
                Controls.Remove(_webView);
                _webView.Dispose();
                _webView = null;
            }

            if (_environment == null || _needsRecreate)
            {
                var userDataFolder = Path.Combine(Path.GetTempPath(), "LiteRestaurantPrintServer", "WebView2");
                var options = new CoreWebView2EnvironmentOptions(
                    // Keep painting even though this window is never visible on screen.
                    "--disable-features=CalculateNativeWinOcclusion " +
                    "--disable-backgrounding-occluded-windows " +
                    "--disable-renderer-backgrounding " +
                    "--disable-background-timer-throttling");
                _environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder, options);
            }

            _needsRecreate = false;
            var webView = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(webView);
            await webView.EnsureCoreWebView2Async(_environment);
            webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            webView.CoreWebView2.ProcessFailed += (_, e) =>
            {
                Console.WriteLine($"WebView2 process failed: {e.ProcessFailedKind}");
                _needsRecreate = true;
            };
            webView.Visible = true;
            _webView = webView;
            return webView;
        }
    }
}
