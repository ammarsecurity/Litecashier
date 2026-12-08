using Microsoft.AspNetCore.Mvc;
using PrintServer.Models;
using PrintServer.Services;

namespace PrintServer.Controllers;

[ApiController]
[Route("[controller]")]
public class PrintController : ControllerBase
{
    private readonly PrintService _printService;
    private readonly ReceiptPrintPipeline _pipeline;
    private readonly ILogger<PrintController> _logger;

    public PrintController(PrintService printService, ReceiptPrintPipeline pipeline, ILogger<PrintController> logger)
    {
        _printService = printService;
        _pipeline = pipeline;
        _logger = logger;
    }

    private IActionResult ToResponse(PrintOutcome outcome)
    {
        if (outcome.Success)
        {
            return Ok(new
            {
                success = true,
                message = outcome.Message,
                method = outcome.Method,
                elapsedMs = outcome.ElapsedMs
            });
        }

        return StatusCode(500, new
        {
            success = false,
            error = "Print failed",
            message = outcome.Message,
            method = outcome.Method,
            elapsedMs = outcome.ElapsedMs
        });
    }

    [HttpPost]
    public async Task<IActionResult> PrintReceipt([FromBody] object? requestData)
    {
        try
        {
            _logger.LogInformation("Received print request");

            if (requestData == null)
            {
                _logger.LogWarning("Print request data is null");
                return BadRequest(new { error = "No data provided" });
            }

            // Deserialize to dynamic first to handle both camelCase and PascalCase
            var jsonString = System.Text.Json.JsonSerializer.Serialize(requestData);
            var options = new System.Text.Json.JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
            };
            options.Converters.Add(new Models.FlexibleDecimalJsonConverter());
            options.Converters.Add(new Models.FlexibleNullableDecimalJsonConverter());
            
            var data = System.Text.Json.JsonSerializer.Deserialize<PrintRequest>(jsonString, options);
            
            if (data == null)
            {
                _logger.LogWarning("Failed to deserialize print request");
                return BadRequest(new { error = "Invalid request data format" });
            }

            var printerName = data.PrinterName;
            var printerType = data.PrinterType ?? "windows";

            _logger.LogInformation($"Printer Name: {printerName}");
            _logger.LogInformation($"Printer Type: {printerType}");
            _logger.LogInformation($"Has HTML Content: {!string.IsNullOrWhiteSpace(data.HtmlContent)}");
            _logger.LogInformation($"HTML Content Length: {data.HtmlContent?.Length ?? 0}");

            var htmlContent = data.HtmlContent;
            if (string.IsNullOrWhiteSpace(htmlContent))
            {
                _logger.LogInformation("No HTML content, formatting receipt from JSON data as HTML");
                htmlContent = _printService.FormatReceipt(data);
            }

            var outcome = await _pipeline.PrintAsync(htmlContent, printerName, HttpContext.RequestAborted);
            return ToResponse(outcome);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in print_receipt");
            _logger.LogError($"Exception details: {ex.Message}");
            _logger.LogError($"Stack trace: {ex.StackTrace}");
            return StatusCode(500, new
            {
                error = "Internal server error",
                message = ex.Message
            });
        }
    }

    [HttpPost("html")]
    public async Task<IActionResult> PrintHtml([FromBody] PrintRequest? data)
    {
        try
        {
            _logger.LogInformation("Received HTML print request");

            if (data == null || string.IsNullOrWhiteSpace(data.HtmlContent))
            {
                return BadRequest(new { error = "No HTML content provided" });
            }

            var outcome = await _pipeline.PrintAsync(data.HtmlContent, data.PrinterName, HttpContext.RequestAborted);
            return ToResponse(outcome);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in print_html");
            return StatusCode(500, new
            {
                error = "Internal server error",
                message = ex.Message
            });
        }
    }
}

