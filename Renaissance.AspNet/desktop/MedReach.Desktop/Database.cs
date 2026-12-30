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

        var (exists, _) = await RunAsync(tool, $"info {Instance}", cancellationToken);
        if (!exists)
        {
            await MustAsync(tool, $"create {Instance} {Version}", cancellationToken);
        }

        await MustAsync(tool, $"start {Instance}", cancellationToken);
    }

    private static async Task MustAsync(string tool, string arguments, CancellationToken cancellationToken)
    {
        var (ok, output) = await RunAsync(tool, arguments, cancellationToken);
        if (!ok)
        {
            Log.Write($"SqlLocalDB {arguments}: {output}");
            throw new InvalidOperationException("The database could not start. Restart Windows and try again.");
        }
    }

    private static async Task<(bool Ok, string Output)> RunAsync(string tool, string arguments, CancellationToken cancellationToken)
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
        return (process.ExitCode == 0, (await output + await errors).Trim());
    }
}
