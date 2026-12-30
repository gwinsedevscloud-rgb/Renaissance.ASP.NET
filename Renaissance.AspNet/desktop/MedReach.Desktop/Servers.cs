using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MedReach.Desktop;

/// <summary>Starts the API, the website and the tablet app, and stops them with this window.</summary>
internal sealed class Servers : IAsyncDisposable
{
    private readonly KillWithParent _together = new();
    private readonly List<Process> _processes = [];
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private FieldHost? _field;
    private bool _stopping;

    /// <summary>One of them ended although nobody closed MedReach.</summary>
    public event Action? Died;

    public async Task StartAsync(IProgress<string> progress, CancellationToken cancellationToken)
    {
        _stopping = false;
        Places.Create();
        var used = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(l => l.Port).ToHashSet();
        if (new[] { Places.ApiPort, Places.WebPort, Places.FieldPort }.Any(used.Contains))
        {
            throw new InvalidOperationException(
                "Another copy of MedReach is already running on this computer. Close it first, or restart Windows, then try again.");
        }

        progress.Report("Starting the database…");
        await Database.StartAsync(cancellationToken);

        progress.Report("Preparing the records… the first time takes a minute or two");
        var api = Launch("api", "Renaissance.Api.exe", Places.ApiPort, new()
        {
            ["ConnectionStrings__DefaultConnection"] = Database.ConnectionString,
            ["Jwt__Key"] = SigningKey(),
            ["Backup__Directory"] = Places.Backups
        });
        await WaitAsync(new Uri(Places.Api, "api/cloud-connection/state"), api, cancellationToken);

        progress.Report("Opening MedReach…");
        var web = Launch("web", "Renaissance.Web.exe", Places.WebPort, []);
        _field = await FieldHost.StartAsync(cancellationToken);
        await WaitAsync(new Uri(Places.Web, "forgot-password"), web, cancellationToken);
    }

    private Process Launch(string folder, string program, int port, Dictionary<string, string> settings)
    {
        var directory = Path.Combine(Places.Program, folder);
        var start = new ProcessStartInfo(Path.Combine(directory, program))
        {
            WorkingDirectory = directory,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Lan";
        start.Environment["ASPNETCORE_URLS"] = $"http://0.0.0.0:{port}";
        foreach (var (name, value) in settings)
        {
            start.Environment[name] = value;
        }

        var file = Path.Combine(Places.Logs, folder + ".log");
        if (File.Exists(file))
        {
            File.Move(file, Path.Combine(Places.Logs, folder + ".previous.log"), overwrite: true);
        }

        var log = TextWriter.Synchronized(new StreamWriter(file) { AutoFlush = true });
        var written = 0L;
        void Keep(object sender, DataReceivedEventArgs e)
        {
            // Enough to find out what went wrong, without filling the disk during a long outreach.
            if (e.Data is not null && Interlocked.Add(ref written, e.Data.Length) < 20_000_000)
            {
                try
                {
                    log.WriteLine(e.Data);
                }
                catch (IOException)
                {
                }
            }
        }

        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.Exited += (_, _) =>
        {
            if (!_stopping)
            {
                Log.Write($"{program} ended by itself.");
                Died?.Invoke();
            }
        };
        process.Start();
        _together.Add(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _processes.Add(process);
        return process;
    }

    private async Task WaitAsync(Uri address, Process process, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow.AddMinutes(10);
        while (DateTime.UtcNow < until)
        {
            if (process.HasExited)
            {
                break;
            }

            try
            {
                using var response = await _http.GetAsync(address, cancellationToken);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Still starting.
            }

            await Task.Delay(500, cancellationToken);
        }

        throw new InvalidOperationException("MedReach could not start. Your records are safe. Try again, and if it still fails send the log files to support.");
    }

    public async Task StopAsync()
    {
        _stopping = true;
        if (_field is not null)
        {
            await _field.DisposeAsync();
            _field = null;
        }

        foreach (var process in _processes)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException)
            {
                // Already gone.
            }

            process.Dispose();
        }

        _processes.Clear();
    }

    /// <summary>Signs the logins on this computer. Made here once, and encrypted for this Windows account.</summary>
    private static string SigningKey()
    {
        var file = Path.Combine(Places.Home, "signing.key");
        if (File.Exists(file))
        {
            try
            {
                return Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException)
            {
                // Copied from another computer. A new key only means that people sign in again.
            }
        }

        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        File.WriteAllBytes(file, ProtectedData.Protect(Encoding.ASCII.GetBytes(key), null, DataProtectionScope.CurrentUser));
        return key;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _http.Dispose();
        _together.Dispose();
    }

    /// <summary>A Windows job: if this window crashes or is ended in Task Manager, Windows ends the servers with it.</summary>
    private sealed class KillWithParent : IDisposable
    {
        private readonly IntPtr _job = CreateJobObject(IntPtr.Zero, null);

        public KillWithParent()
        {
            var limits = new ExtendedLimits { Basic = { LimitFlags = 0x2000 } }; // kill on close
            SetInformationJobObject(_job, 9, ref limits, Marshal.SizeOf<ExtendedLimits>());
        }

        public void Add(Process process) => AssignProcessToJobObject(_job, process.Handle);

        public void Dispose() => CloseHandle(_job);

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, int length);

        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
