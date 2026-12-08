using System.Runtime.InteropServices;
using System.Text;

namespace PrintServer.Services;

public class RawPrinterHelper
{
    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool OpenPrinter([MarshalAs(UnmanagedType.LPTStr)] string szPrinter, out IntPtr hPrinter, IntPtr pd);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool StartDocPrinter(IntPtr hPrinter, int level, [In, MarshalAs(UnmanagedType.LPStruct)] DOCINFOA di);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public class DOCINFOA
    {
        [MarshalAs(UnmanagedType.LPTStr)]
        public string pDocName = string.Empty;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string pOutputFile = string.Empty;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string pDataType = string.Empty;
    }

    public static bool SendBytesToPrinter(string szPrinterName, byte[] pBytes, string documentName = "LiteCashier Receipt")
    {
        IntPtr hPrinter = IntPtr.Zero;
        DOCINFOA di = new DOCINFOA();
        bool bSuccess = false;
        int dwWritten = 0;

        di.pDocName = string.IsNullOrWhiteSpace(documentName) ? "LiteCashier Receipt" : documentName;
        di.pDataType = "RAW";

        try
        {
            if (OpenPrinter(szPrinterName, out hPrinter, IntPtr.Zero))
            {
                if (StartDocPrinter(hPrinter, 1, di))
                {
                    if (StartPagePrinter(hPrinter))
                    {
                        IntPtr pUnmanagedBytes = Marshal.AllocCoTaskMem(pBytes.Length);
                        Marshal.Copy(pBytes, 0, pUnmanagedBytes, pBytes.Length);
                        bSuccess = WritePrinter(hPrinter, pUnmanagedBytes, pBytes.Length, out dwWritten);
                        Marshal.FreeCoTaskMem(pUnmanagedBytes);
                        EndPagePrinter(hPrinter);
                    }
                    EndDocPrinter(hPrinter);
                }
                ClosePrinter(hPrinter);
            }

            if (bSuccess == false)
            {
                int dwError = Marshal.GetLastWin32Error();
                Console.WriteLine($"Error writing to printer. Error code: {dwError}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Exception in SendBytesToPrinter: {ex.Message}");
            Console.WriteLine($"Stack trace: {ex.StackTrace}");
            bSuccess = false;
        }

        return bSuccess;
    }

    private const uint JobControlDelete = 5;
    private const uint JobStatusError = 0x00000002;
    private const uint JobStatusOffline = 0x00000020;
    private const uint JobStatusPaperOut = 0x00000040;
    private const uint JobStatusBlocked = 0x00000200;
    private const uint JobStatusUserIntervention = 0x00000400;
    private const uint JobStatusFailed = JobStatusError | JobStatusOffline | JobStatusPaperOut | JobStatusBlocked | JobStatusUserIntervention;

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GetPrinter(IntPtr hPrinter, uint level, IntPtr pPrinter, uint cbBuf, out uint needed);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool EnumJobs(
        IntPtr hPrinter,
        uint firstJob,
        uint noJobs,
        uint level,
        IntPtr pJob,
        uint cbBuf,
        out uint pcbNeeded,
        out uint pcReturned);

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool SetJob(IntPtr hPrinter, uint jobId, uint level, IntPtr pJob, uint command);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct JobInfo1
    {
        public uint JobId;
        public IntPtr pPrinterName;
        public IntPtr pMachineName;
        public IntPtr pUserName;
        public IntPtr pDocument;
        public IntPtr pDatatype;
        public IntPtr pStatus;
        public uint Status;
        public uint Priority;
        public uint Position;
        public uint TotalPages;
        public uint PagesPrinted;
        public SystemTime Submitted;
    }

    /// <summary>
    /// WebView2 HTML jobs on POS-80 drivers sit in the queue as Error and block later prints.
    /// </summary>
    public static void DeleteStuckHtmlJobs(string printerName)
    {
        try
        {
            foreach (var job in EnumerateJobs(printerName))
            {
                if ((job.Status & JobStatusFailed) == 0)
                    continue;

                if (OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
                {
                    try
                    {
                        if (SetJob(hPrinter, job.JobId, 0, IntPtr.Zero, JobControlDelete))
                            Console.WriteLine($"Removed failed print job {job.JobId} ({job.Document})");
                    }
                    finally
                    {
                        ClosePrinter(hPrinter);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WARNING: Could not clear stuck print jobs: {ex.Message}");
        }
    }

    public static HashSet<uint> SnapshotJobIds(string printerName)
    {
        try
        {
            return EnumerateJobs(printerName).Select(job => job.JobId).ToHashSet();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WARNING: Could not snapshot print jobs: {ex.Message}");
            return new HashSet<uint>();
        }
    }

    /// <summary>
    /// True when a job created after <paramref name="previousIds"/> stays out of the error state.
    /// Older retained jobs are ignored so they cannot fake a failure or a success.
    /// </summary>
    public static bool WaitUntilNewJobAccepted(string printerName, IReadOnlySet<uint> previousIds, int attempts = 6)
    {
        var sawHealthy = false;
        try
        {
            for (var i = 0; i < attempts; i++)
            {
                Thread.Sleep(500);
                foreach (var job in EnumerateJobs(printerName))
                {
                    if (previousIds.Contains(job.JobId))
                        continue;
                    if ((job.Status & JobStatusFailed) != 0)
                    {
                        Console.WriteLine($"Spooler rejected new job {job.JobId} ({job.Document})");
                        return false;
                    }

                    sawHealthy = true;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WARNING: Could not read print queue: {ex.Message}");
            return false;
        }

        if (!sawHealthy)
            Console.WriteLine("No new print job stayed visible in the queue");

        if (PrinterIsInError(printerName))
        {
            Console.WriteLine("Printer is in an error state (offline, paper, or a stuck job is blocking the port)");
            return false;
        }

        return true;
    }

    public static bool PrinterIsInError(string printerName)
    {
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            return false;

        IntPtr buffer = IntPtr.Zero;
        try
        {
            GetPrinter(hPrinter, 6, IntPtr.Zero, 0, out var needed);
            if (needed == 0)
                return false;

            buffer = Marshal.AllocHGlobal((int)needed);
            if (!GetPrinter(hPrinter, 6, buffer, needed, out _))
                return false;

            var status = (uint)Marshal.ReadInt32(buffer);
            const uint bad = 0x1 | 0x2 | 0x8 | 0x10 | 0x80;
            return (status & bad) != 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WARNING: Could not read printer status: {ex.Message}");
            return false;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
            ClosePrinter(hPrinter);
        }
    }

    public static bool HasErrorJob(string printerName, string documentContains)
    {
        try
        {
            return EnumerateJobs(printerName).Any(job =>
                (job.Status & JobStatusFailed) != 0
                && (job.Document ?? "").Contains(documentContains, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WARNING: Could not read print queue: {ex.Message}");
            return false;
        }
    }

    private static List<(uint JobId, string? Document, uint Status)> EnumerateJobs(string printerName)
    {
        var jobs = new List<(uint, string?, uint)>();
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            return jobs;

        IntPtr buffer = IntPtr.Zero;
        try
        {
            EnumJobs(hPrinter, 0, 64, 1, IntPtr.Zero, 0, out var needed, out _);
            if (needed == 0)
                return jobs;

            buffer = Marshal.AllocHGlobal((int)needed);
            if (!EnumJobs(hPrinter, 0, 64, 1, buffer, needed, out _, out var returned))
                return jobs;

            var structSize = Marshal.SizeOf<JobInfo1>();
            var count = (int)returned;
            if (count <= 0 || structSize <= 0 || count * structSize > needed)
                return jobs;

            for (var i = 0; i < count; i++)
            {
                var job = Marshal.PtrToStructure<JobInfo1>(buffer + (i * structSize));
                var doc = job.pDocument == IntPtr.Zero ? null : Marshal.PtrToStringAuto(job.pDocument);
                jobs.Add((job.JobId, doc, job.Status));
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
            ClosePrinter(hPrinter);
        }

        return jobs;
    }
}

