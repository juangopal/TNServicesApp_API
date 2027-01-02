using System.Runtime.InteropServices;
using System.Text;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <summary>[01-01-2027] New (Group 1 point 3). What the avatar menu shows to administrators: no file names, no people.</summary>
/// <param name="State">"checking", "connected" (on), "problem" (off: every upload is refused) or "off" (not Windows).</param>
/// <param name="Refused">Files refused as unsafe since the API started; LastRefusedAt = the latest.</param>
public sealed record FileScanStatus(string State, string? Problem, DateTime? CheckedAt, int Refused, DateTime? LastRefusedAt);

/// <summary>
/// [01-01-2027] New (Group 1 point 3; owner: "Ok as to be safe and secure based on your wish"). Every uploaded file (photos,
/// mark sheets, Aadhaar proofs) is checked by Windows' own antivirus (Microsoft Defender, or an antivirus that replaced it)
/// through AMSI, in this server's memory, before it is stored (PhotoStore). Nothing leaves the server.
///   Threat found:        FILE_UNSAFE; the API log says who and which folder, never the file or its name.
///   The check can't run: FILE_CHECK_UNAVAILABLE; the file is refused, never stored unchecked.
/// Is it really on? AMSI says "clean" when no antivirus listens, so Microsoft's harmless AMSI test text must be found: at
/// start-up, then before an upload once the last proof is 6 hours old (each proof shows in Defender's protection history
/// as "Virus:Win32/MpTest!amsi", so it stays rare), and every 5 minutes while off (a failed proof leaves no entry).
/// Measured on this PC: the first check 233 ms (Defender warming up), a 2 MB PDF 43 ms, then about 7 ms.
/// </summary>
public sealed class FileScanner(ILogger<FileScanner> logger) : IHostedService, IDisposable
{
    private const int Detected = 32768;                     // AMSI_RESULT_DETECTED and above: a threat
    private const int BlockedFrom = 16384, BlockedTo = 20479;   // AMSI_RESULT_BLOCKED_BY_ADMIN_START..END: the admin's policy
    private static readonly TimeSpan ProofFor = TimeSpan.FromHours(6), RetryAfter = TimeSpan.FromMinutes(5);
    private const string OffProblem = "Microsoft Defender's real-time protection looks off, so every upload is refused. Turn it on in Windows Security.";

    private readonly Lock _gate = new();
    private IntPtr _context;
    private volatile string _state = "checking";
    private string? _problem;
    private DateTime _checkedAt;   // the last proof, UTC
    private int _refused;
    private DateTime? _lastRefusedAt;

    public Task StartAsync(CancellationToken ct)
    {
        _ = Task.Run(Prove, CancellationToken.None);   // the start-up never waits for Defender
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Answers at once. While off, a look after 5 minutes proves again (no entry in Defender's history).</summary>
    public FileScanStatus Current()
    {
        if (_state == "problem" && DateTime.UtcNow - _checkedAt > RetryAfter) _ = Task.Run(Prove);
        return new(_state, _problem, _checkedAt == default ? null : _checkedAt, _refused, _lastRefusedAt);
    }

    /// <summary>Throws StorageException when the file is unsafe or the check can't run. kind = a fixed name ("photo.jpg").</summary>
    public void Check(byte[] bytes, string kind, string folder, int actor)
    {
        if (DateTime.UtcNow - _checkedAt > (_state == "connected" ? ProofFor : RetryAfter)) Prove();
        if (_state != "connected")
            throw new StorageException(ErrorCodes.FileCheckUnavailable, $"An upload was refused: the file check is off ({_problem}).");

        var result = Scan(bytes, kind);
        if (result is null)
        {
            Set("problem", "Windows' file check stopped answering, so every upload is refused until it answers again.");
            throw new StorageException(ErrorCodes.FileCheckUnavailable, "An upload was refused: the file check didn't answer.");
        }
        if (result >= Detected || result is >= BlockedFrom and <= BlockedTo)
        {
            Interlocked.Increment(ref _refused);
            _lastRefusedAt = DateTime.UtcNow;
            logger.LogWarning("UNSAFE FILE REFUSED by the file check: user {Actor}, folder {Folder}, kind {Kind}, AMSI result {Result}",
                              actor, folder, kind, result);
            throw new StorageException(ErrorCodes.FileUnsafe, "An upload was refused: the file check found a threat.");
        }
    }

    /// <summary>One proof at a time; a proof made a moment ago by another request is used as it is.</summary>
    private void Prove()
    {
        lock (_gate)
        {
            if (_state != "checking" && DateTime.UtcNow - _checkedAt < TimeSpan.FromSeconds(10)) return;
            try
            {
                if (!OperatingSystem.IsWindows())
                {
                    Set("off", "The file check needs Microsoft Defender on Windows, so every upload is refused.");
                    return;
                }
                if (_context == IntPtr.Zero && AmsiInitialize("TNServicesApp", out _context) != 0)
                {
                    _context = IntPtr.Zero;
                    Set("problem", "Windows' file check (AMSI) can't be started, so every upload is refused.");
                    return;
                }
                var result = Scan(Encoding.Unicode.GetBytes(TestText()), "amsi-test");
                if (result >= Detected) Set("connected", null);
                else Set("problem", OffProblem);
            }
            finally { _checkedAt = DateTime.UtcNow; }
        }
    }

    private int? Scan(byte[] bytes, string name)
    {
        try { return AmsiScanBuffer(_context, bytes, (uint)bytes.Length, name, IntPtr.Zero, out var result) == 0 ? result : null; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>Microsoft's AMSI test text, put together only when used: written as it is, antivirus would flag this program.</summary>
    private static string TestText()
    {
        var text = "6831c4841ca0-0478-9334-b168-ec3c27e7 :elpmaS tseT ISMA".ToCharArray();
        Array.Reverse(text);
        return new string(text);
    }

    /// <summary>Logs only when the state changes.</summary>
    private void Set(string state, string? problem)
    {
        if (state == _state && problem == _problem) return;
        (_state, _problem) = (state, problem);
        if (problem is null) logger.LogInformation("File check ON: every upload is checked by Microsoft Defender (AMSI) before it is stored");
        else logger.LogWarning("File check OFF: {Problem}", problem);
    }

    public void Dispose()
    {
        if (_context != IntPtr.Zero) AmsiUninitialize(_context);
        _context = IntPtr.Zero;
    }

    // amsi.dll only from System32: a file of that name next to the API can never be loaded instead
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("amsi.dll", CharSet = CharSet.Unicode)]
    private static extern int AmsiInitialize(string appName, out IntPtr context);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("amsi.dll")]
    private static extern void AmsiUninitialize(IntPtr context);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("amsi.dll", CharSet = CharSet.Unicode)]
    private static extern int AmsiScanBuffer(IntPtr context, byte[] buffer, uint length, string contentName, IntPtr session, out int result);
}
