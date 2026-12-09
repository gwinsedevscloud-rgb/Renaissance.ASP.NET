namespace Renaissance.Application.Services;

public interface ILanServerLauncher
{
    LanServerLaunchInfo GetInfo();
    LanServerLaunchResult InstallDesktopShortcut();
    LanServerLaunchResult StartLanServer();
}

public class LanServerLaunchInfo
{
    public bool CanManageLanLauncher { get; set; }
    public bool DesktopShortcutExists { get; set; }
    public string? ProjectRoot { get; set; }
    public string? StartCommand { get; set; }
    public string? ShortcutPath { get; set; }
    public bool EnableCloudUpload { get; set; }
    public bool LanReady { get; set; }
}

public class LanServerLaunchResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? ShortcutPath { get; set; }
}
