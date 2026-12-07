using Microsoft.AspNetCore.Mvc;
using PrintServer.Services;

namespace PrintServer.Controllers;

[ApiController]
[Route("[controller]")]
public class HealthController : ControllerBase
{
    private readonly ConfigurationService _configService;
    private readonly PrintService _printService;

    public HealthController(ConfigurationService configService, PrintService printService)
    {
        _configService = configService;
        _printService = printService;
    }

    [HttpGet]
    public IActionResult Get()
    {
        // Keep /health instant — never call InstalledPrinters here (can hang 20s+ and break UI/launcher).
        var config = _configService.GetConfig();
        var cached = _printService.GetCachedPrintersOrEmpty();

        return Ok(new
        {
            status = "ok",
            printer = new
            {
                available = cached.Count > 0 || !string.IsNullOrWhiteSpace(config.WindowsPrinterName),
                type = config.Type
            },
            windows_default_printer = (string?)null,
            config = new
            {
                printer_type = config.Type,
                windows_printer_name = config.WindowsPrinterName
            }
        });
    }
}

