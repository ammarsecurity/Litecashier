using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PrintServer.Services;

/// <summary>
/// Thin winspool wrapper. Unlike PrintAsync / PrintDocument, it returns the real job id,
/// so the caller can follow the job until the printer has taken it (or rejected it).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Spooler
{
    public const string JobPrefix = "LiteRestaurant";

    // JOB_STATUS_*
    private const uint JobPaused = 0x1;
    private const uint JobError = 0x2;
    private const uint JobDeleting = 0x4;
    private const uint JobPrinting = 0x10;
    private const uint JobOffline = 0x20;
    private const uint JobPaperOut = 0x40;
    private const uint JobPrinted = 0x80;
    private const uint JobDeleted = 0x100;
    private const uint JobBlocked = 0x200;
    private const uint JobUserIntervention = 0x400;
    private const uint JobComplete = 0x1000;
    private const uint JobFailedMask = JobError | JobOffline | JobPaperOut | JobBlocked | JobUserIntervention;

    // PRINTER_STATUS_* / PRINTER_ATTRIBUTE_*
    public const uint PrinterPaused = 0x1;
    public const uint PrinterError = 0x2;
    public const uint PrinterPaperJam = 0x8;
    public const uint PrinterPaperOut = 0x10;
    public const uint PrinterOffline = 0x80;
    public const uint PrinterNotAvailable = 0x1000;
    public const uint PrinterUserIntervention = 0x100000;
    public const uint PrinterDoorOpen = 0x400000;
    public const uint AttributeWorkOffline = 0x400;

    private const uint JobControlDelete = 5;
    private const int ErrorInvalidParameter = 87;

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocPrinter(IntPtr hPrinter, int level, ref DocInfo1 pDocInfo);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, byte[] pBuf, int cbBuf, out int pcWritten);

    [DllImport("winspool.drv", EntryPoint = "GetJobW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetJob(IntPtr hPrinter, uint jobId, uint level, IntPtr pJob, uint cbBuf, out uint pcbNeeded);

    [DllImport("winspool.drv", EntryPoint = "SetJobW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetJob(IntPtr hPrinter, uint jobId, uint level, IntPtr pJob, uint command);

    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumJobs(IntPtr hPrinter, uint firstJob, uint noJobs, uint level, IntPtr pJob, uint cbBuf, out uint pcbNeeded, out uint pcReturned);

    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetPrinter(IntPtr hPrinter, uint level, IntPtr pPrinter, uint cbBuf, out uint pcbNeeded);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo1
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDatatype;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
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

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo2
    {
        public IntPtr pServerName;
        public IntPtr pPrinterName;
        public IntPtr pShareName;
        public IntPtr pPortName;
        public IntPtr pDriverName;
        public IntPtr pComment;
        public IntPtr pLocation;
        public IntPtr pDevMode;
        public IntPtr pSepFile;
        public IntPtr pPrintProcessor;
        public IntPtr pDatatype;
        public IntPtr pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    public sealed record PrinterInfo(string Name, string Port, string Driver, uint Attributes, uint Status, uint JobCount)
    {
        public bool WorkOffline => (Attributes & AttributeWorkOffline) != 0;
        public bool Paused => (Status & PrinterPaused) != 0;
    }

    public sealed record JobSnapshot(uint JobId, string Document, uint Status);

    public enum JobState { Queued, Printing, Done, Failed }

    public sealed record JobCheck(JobState State, uint Status);

    /// <summary>Exact printer info, or null when Windows has no printer with that name.</summary>
    public static PrinterInfo? GetPrinterInfo(string printerName)
    {
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            return null;

        var buffer = IntPtr.Zero;
        try
        {
            GetPrinter(hPrinter, 2, IntPtr.Zero, 0, out var needed);
            if (needed == 0)
                return new PrinterInfo(printerName, "", "", 0, 0, 0);

            buffer = Marshal.AllocHGlobal((int)needed);
            if (!GetPrinter(hPrinter, 2, buffer, needed, out _))
                return new PrinterInfo(printerName, "", "", 0, 0, 0);

            var info = Marshal.PtrToStructure<PrinterInfo2>(buffer);
            return new PrinterInfo(
                Marshal.PtrToStringUni(info.pPrinterName) ?? printerName,
                Marshal.PtrToStringUni(info.pPortName) ?? "",
                Marshal.PtrToStringUni(info.pDriverName) ?? "",
                info.Attributes,
                info.Status,
                info.cJobs);
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
            ClosePrinter(hPrinter);
        }
    }

    /// <summary>Writes a RAW job and returns its spooler job id.</summary>
    public static uint SendRaw(string printerName, byte[] data, string documentName)
    {
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"OpenPrinter failed for '{printerName}'");

        try
        {
            var doc = new DocInfo1
            {
                pDocName = documentName,
                pOutputFile = null,
                pDatatype = "RAW"
            };

            var jobId = StartDocPrinter(hPrinter, 1, ref doc);
            if (jobId <= 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "StartDocPrinter (RAW) failed");

            try
            {
                if (!StartPagePrinter(hPrinter))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "StartPagePrinter failed");

                if (!WritePrinter(hPrinter, data, data.Length, out var written) || written != data.Length)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"WritePrinter wrote {written}/{data.Length} bytes");

                EndPagePrinter(hPrinter);
            }
            finally
            {
                EndDocPrinter(hPrinter);
            }

            return (uint)jobId;
        }
        finally
        {
            ClosePrinter(hPrinter);
        }
    }

    public static JobCheck CheckJob(string printerName, uint jobId)
    {
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            return new JobCheck(JobState.Queued, 0);

        var buffer = IntPtr.Zero;
        try
        {
            GetJob(hPrinter, jobId, 1, IntPtr.Zero, 0, out var needed);
            if (needed == 0)
            {
                // The spooler drops the job once the port has delivered it.
                return Marshal.GetLastWin32Error() == ErrorInvalidParameter
                    ? new JobCheck(JobState.Done, 0)
                    : new JobCheck(JobState.Queued, 0);
            }

            buffer = Marshal.AllocHGlobal((int)needed);
            if (!GetJob(hPrinter, jobId, 1, buffer, needed, out _))
            {
                return Marshal.GetLastWin32Error() == ErrorInvalidParameter
                    ? new JobCheck(JobState.Done, 0)
                    : new JobCheck(JobState.Queued, 0);
            }

            var status = Marshal.PtrToStructure<JobInfo1>(buffer).Status;
            if ((status & JobFailedMask) != 0)
                return new JobCheck(JobState.Failed, status);
            if ((status & (JobPrinted | JobComplete | JobDeleted | JobDeleting)) != 0)
                return new JobCheck(JobState.Done, status);
            if ((status & JobPrinting) != 0)
                return new JobCheck(JobState.Printing, status);
            return new JobCheck(JobState.Queued, status);
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
            ClosePrinter(hPrinter);
        }
    }

    public static List<JobSnapshot> EnumerateJobs(string printerName)
    {
        var jobs = new List<JobSnapshot>();
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            return jobs;

        var buffer = IntPtr.Zero;
        try
        {
            EnumJobs(hPrinter, 0, 256, 1, IntPtr.Zero, 0, out var needed, out _);
            if (needed == 0)
                return jobs;

            buffer = Marshal.AllocHGlobal((int)needed);
            if (!EnumJobs(hPrinter, 0, 256, 1, buffer, needed, out _, out var returned))
                return jobs;

            var size = Marshal.SizeOf<JobInfo1>();
            for (var i = 0; i < returned; i++)
            {
                var job = Marshal.PtrToStructure<JobInfo1>(buffer + i * size);
                var doc = job.pDocument == IntPtr.Zero ? "" : Marshal.PtrToStringUni(job.pDocument) ?? "";
                jobs.Add(new JobSnapshot(job.JobId, doc, job.Status));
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

    public static bool DeleteJob(string printerName, uint jobId)
    {
        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
            return false;
        try
        {
            return SetJob(hPrinter, jobId, 0, IntPtr.Zero, JobControlDelete);
        }
        finally
        {
            ClosePrinter(hPrinter);
        }
    }

    /// <summary>
    /// Removes jobs that would block this print: anything in an error state, and our own
    /// leftovers (we wait for every job we send, so one still queued here is stale).
    /// Healthy jobs from other programs are left alone.
    /// </summary>
    public static int ClearBlockingJobs(string printerName)
    {
        var removed = 0;
        foreach (var job in EnumerateJobs(printerName))
        {
            var failed = (job.Status & JobFailedMask) != 0;
            var ours = job.Document.StartsWith(JobPrefix, StringComparison.OrdinalIgnoreCase)
                       || job.Document.Contains("data_text_html", StringComparison.OrdinalIgnoreCase)
                       || job.Document.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase);
            var staleOurs = ours && (job.Status & JobPrinting) == 0;
            if (!failed && !staleOurs)
                continue;

            if (DeleteJob(printerName, job.JobId))
            {
                removed++;
                Console.WriteLine($"Removed blocking job {job.JobId} '{job.Document}' (status 0x{job.Status:X})");
            }
        }

        return removed;
    }

    public static string DescribeJobFailure(uint status)
    {
        if ((status & JobPaperOut) != 0)
            return "نفد الورق من الطابعة";
        if ((status & JobOffline) != 0)
            return "الطابعة غير متصلة — تحقق من كابل USB والتشغيل";
        if ((status & JobUserIntervention) != 0)
            return "الطابعة تحتاج تدخّلاً (غطاء مفتوح أو ورق عالق)";
        if ((status & JobPaused) != 0)
            return "أمر الطباعة متوقف مؤقتاً في ويندوز";
        return "الطابعة رفضت أمر الطباعة — تحقق من توصيل الطابعة وأنها تعمل";
    }

    public static string? DescribePrinterProblem(PrinterInfo info)
    {
        if (info.WorkOffline)
            return "الطابعة مضبوطة على «استخدام الطابعة دون اتصال» في ويندوز — افتح قائمة انتظار الطابعة وألغِ هذا الخيار";
        if (info.Paused)
            return "الطابعة متوقفة مؤقتاً (Pause) في ويندوز — افتح قائمة انتظار الطابعة واختر «استئناف»";
        return null;
    }

    public static string? DescribePrinterStatus(uint status)
    {
        if ((status & PrinterPaperOut) != 0) return "نفد الورق من الطابعة";
        if ((status & PrinterPaperJam) != 0) return "ورق عالق في الطابعة";
        if ((status & PrinterDoorOpen) != 0) return "غطاء الطابعة مفتوح";
        if ((status & (PrinterOffline | PrinterNotAvailable)) != 0) return "الطابعة غير متصلة — تحقق من كابل USB والتشغيل";
        if ((status & (PrinterError | PrinterUserIntervention)) != 0) return "الطابعة في حالة خطأ";
        return null;
    }
}
