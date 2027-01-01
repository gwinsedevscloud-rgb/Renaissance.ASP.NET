using System.Diagnostics;

namespace MedReach.Desktop;

/// <summary>The database that comes with the installer: SQL Server Express LocalDB, with an instance of its own for MedReach.</summary>
internal static class Database
{
    private const string Instance = "MedReach";
    private const string Version = "16.0";

    /// <summary>Another database can be named here, for example one from an earlier outreach on this computer.</summary>
    private static string? Chosen => Environment.GetEnvironmentVariable("MEDREACH_DATABASE") is { Length: > 0 } value ? value : null;

    public static string ConnectionString => Chosen
        ?? $"Server=(localdb)\\{Instance};AttachDbFilename={Path.Combine(Places.Data, "MedReach.mdf")};Database=MedReachDesktop;"
           + "Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;Connect Timeout=60";

    public static async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Chosen is not null)
        {
            return;
        }

        var tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Microsoft SQL Server", "160", "Tools", "Binn", "SqlLocalDB.exe");
        if (!File.Exists(tool))
        {
            throw new InvalidOperationException("The database is missing from this computer. Run the MedReach installer again.");
        }

        // The tool ends with "no error" even when it failed, and its messages are in the language of Windows.
        // So what counts is what it shows afterwards: the instance in its list, and the pipe of a running one.
        if (!await ExistsAsync(tool, cancellationToken))
        {
            var created = await RunAsync(tool, $"create {Instance} {Version}", cancellationToken);
            if (!await ExistsAsync(tool, cancellationToken))
            {
                throw Failed("create", created);
            }
        }

        var started = await RunAsync(tool, $"start {Instance}", cancellationToken);
        if (!(await RunAsync(tool, $"info {Instance}", cancellationToken)).Contains(@"np:\\", StringComparison.OrdinalIgnoreCase))
        {
            throw Failed("start", started);
        }
    }

    private static async Task<bool> ExistsAsync(string tool, CancellationToken cancellationToken) =>
        (await RunAsync(tool, "info", cancellationToken))
            .Split('\n', StringSplitOptions.TrimEntries)
            .Contains(Instance, StringComparer.OrdinalIgnoreCase);

    private static InvalidOperationException Failed(string step, string output)
    {
        Log.Write($"SqlLocalDB {step}: {output}");
        return new InvalidOperationException("The database could not start. Restart Windows and try again.");
    }

    private static async Task<string> RunAsync(string tool, string arguments, CancellationToken cancellationToken)
    {
        using var process = Process.Start(new ProcessStartInfo(tool, arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (await output + await errors).Trim();
    }
}
