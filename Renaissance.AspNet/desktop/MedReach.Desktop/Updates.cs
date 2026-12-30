using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

namespace MedReach.Desktop;

/// <summary>Looks for a newer installer when there is internet. Nothing is installed until somebody presses the button.</summary>
internal static class Updates
{
    private const string Folder = "https://github.com/gwinsedevscloud-rgb/Renaissance.ASP.NET/releases/download/desktop-latest/";

    public static Version Current { get; } = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);

    /// <summary>The newer version and the fingerprint of its installer, or null when this is the newest or there is no internet.</summary>
    public static async Task<(Version Version, string Sha256)?> FindAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var lines = (await http.GetStringAsync(Folder + "version.txt")).Split('\n', StringSplitOptions.TrimEntries);
            return lines.Length >= 2 && Version.TryParse(lines[0], out var latest) && latest > Current && lines[1].Length == 64 ? (latest, lines[1]) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    public static async Task<string> DownloadAsync(string sha256)
    {
        var file = Path.Combine(Path.GetTempPath(), "MedReach-Setup.exe");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(60) };
        await using (var from = await http.GetStreamAsync(Folder + "MedReach-Setup.exe"))
        await using (var to = File.Create(file))
        {
            await from.CopyToAsync(to);
        }

        await using var check = File.OpenRead(file);
        if (!Convert.ToHexString(await SHA256.HashDataAsync(check)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The update did not arrive completely. Try again.");
        }

        return file;
    }

    public static void Install(string file) => Process.Start(new ProcessStartInfo(file, "/SILENT") { UseShellExecute = true });
}
