namespace MedReach.Desktop;

/// <summary>Where things are. The program itself is read-only; everything it writes is in the Windows user's own folder.</summary>
internal static class Places
{
    public const int ApiPort = 5280, WebPort = 5281, FieldPort = 5121;

    public static readonly string Program = AppContext.BaseDirectory;

    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MedReach");
    public static readonly string Data = Path.Combine(Home, "data");
    public static readonly string Backups = Path.Combine(Home, "backups");
    public static readonly string Logs = Path.Combine(Home, "logs");

    public static readonly Uri Web = new($"http://127.0.0.1:{WebPort}/");
    public static readonly Uri Api = new($"http://127.0.0.1:{ApiPort}/");

    public static void Create()
    {
        foreach (var folder in new[] { Data, Backups, Logs })
        {
            Directory.CreateDirectory(folder);
        }
    }
}

internal static class Log
{
    private static readonly Lock Gate = new();

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Places.Logs);
                File.AppendAllText(Path.Combine(Places.Logs, "desktop.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // A full disk must not stop the outreach.
        }
    }
}
