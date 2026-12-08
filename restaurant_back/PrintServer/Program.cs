using PrintServer.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Add CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

// Register services
builder.Services.AddSingleton<ConfigurationService>();
builder.Services.AddScoped<PrintService>();
// One long-lived WebView2 for all receipts (a new one per print cost seconds each time).
builder.Services.AddSingleton<ReceiptRenderer>();
builder.Services.AddSingleton<ReceiptPrintPipeline>();

// IPv4 + IPv6. 0.0.0.0 leaves [::1] closed, so http://localhost:5000 fails on many clients.
builder.WebHost.UseUrls("http://*:5000");

var app = builder.Build();

// Swagger only in Development — production opens /swagger by mistake and confuses users
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowAll");
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthorization();
app.MapControllers();

// Root used to 404 / land on Swagger — return a clear status instead
app.MapGet("/", () => Results.Redirect("/health"));

Console.WriteLine("=" + new string('=', 49));
Console.WriteLine("Restaurant POS Print Server (C#)");
Console.WriteLine("=" + new string('=', 49));
Console.WriteLine("Windows Print API Available: True");
Console.WriteLine("=" + new string('=', 49));
Console.WriteLine("Starting server on http://*:5000 (IPv4 + IPv6, LAN and localhost)");
Console.WriteLine("Endpoints:");
Console.WriteLine("  GET  /health - Health check");
Console.WriteLine("  POST /print - Print receipt (JSON)");
Console.WriteLine("  POST /print/html - Print HTML content");
Console.WriteLine("  GET  /printers - List available printers");
Console.WriteLine("  GET  /config - Get server configuration");
Console.WriteLine("  PUT  /config - Update server configuration");
Console.WriteLine("  PUT  /config/printer - Set default printer");
Console.WriteLine("=" + new string('=', 49));

app.Lifetime.ApplicationStarted.Register(() =>
{
    // Start the browser now so the first receipt does not pay for it.
    var renderer = app.Services.GetRequiredService<ReceiptRenderer>();
    renderer.Start();
    _ = renderer.WarmUpAsync();

    _ = Task.Run(() =>
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var printService = scope.ServiceProvider.GetRequiredService<PrintService>();
            var printers = printService.GetAvailablePrinters();
            Console.WriteLine($"Cached {printers.Count} Windows printer(s).");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Printer cache warmup failed: {ex.Message}");
        }
    });
});

app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<ReceiptRenderer>().Dispose());

app.Run();
