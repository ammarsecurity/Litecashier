namespace PrintServer.Models;

public class PrinterConfig
{
    public string Type { get; set; } = "windows"; // 'usb', 'serial', 'network', 'file', 'windows'
    public int UsbVendorId { get; set; } = 0x04f9; // Brother printer vendor ID
    public int UsbProductId { get; set; } = 0x2042; // Brother printer product ID
    public string SerialPort { get; set; } = "COM3";
    public string NetworkHost { get; set; } = "192.168.1.100";
    public int NetworkPort { get; set; } = 9100;
    public string? WindowsPrinterName { get; set; } = null; // Use specific printer name or null for default
    public string FilePath { get; set; } = "print_output.txt";
    public bool UseEscPosCommands { get; set; } = true; // Use ESC/POS commands for thermal printers
    public string Encoding { get; set; } = "windows-1256"; // 'utf-8', 'windows-1256', 'cp1256'
    public int EscPosEncoding { get; set; } = 17; // ESC/POS encoding: 16=UTF-8, 17=Windows-1256 (Arabic), 0=PC437

    /// <summary>
    /// How receipts reach the printer: "auto" (thermal printers get ESC/POS raster, others the
    /// Windows driver), "raster" (always ESC/POS raster) or "driver" (always the Windows driver).
    /// </summary>
    public string PrintMode { get; set; } = "auto";

    /// <summary>Per-printer override of <see cref="PrintMode"/>, keyed by Windows printer name.</summary>
    public Dictionary<string, string>? PrinterModes { get; set; }

    /// <summary>Printable width in dots: 576 for 80mm paper, 384 for 58mm.</summary>
    public int PaperWidthDots { get; set; } = 576;

    /// <summary>Per-printer override of <see cref="PaperWidthDots"/>, keyed by Windows printer name.</summary>
    public Dictionary<string, int>? PrinterWidthDots { get; set; }

    /// <summary>
    /// How long a job may sit in the Windows queue without the printer taking it. After that
    /// the job is cancelled (so it cannot come out minutes later) and the print reports failure.
    /// </summary>
    public int JobTimeoutSeconds { get; set; } = 12;
}

