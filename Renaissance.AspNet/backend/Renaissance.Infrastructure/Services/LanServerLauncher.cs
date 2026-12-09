using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Services;

namespace Renaissance.Infrastructure.Services;

public sealed class LanServerLauncher : ILanServerLauncher
{
    private readonly DeploymentOptions _deployment;
    private readonly IHostEnvironment _env;

    public LanServerLauncher(IOptions<DeploymentOptions> deployment, IHostEnvironment env)
    {
        _deployment = deployment.Value;
        _env = env;
    }

    public LanServerLaunchInfo GetInfo()
    {
        var root = FindProjectRoot();
        var desktop = GetDesktopShortcutPath();
        return new LanServerLaunchInfo
        {
            CanManageLanLauncher = root is not null && OperatingSystem.IsWindows(),
            DesktopShortcutExists = desktop is not null && File.Exists(desktop),
            ProjectRoot = root,
            StartCommand = root is null
                ? null
                : $"cd /d \"{root}\" && Start-MedReach-LAN.cmd",
            ShortcutPath = desktop,
            EnableCloudUpload = _deployment.EnableCloudUpload,
            LanReady = _deployment.AllowLanAccess
                && string.Equals(_deployment.BindAddress, "0.0.0.0", StringComparison.OrdinalIgnoreCase)
        };
    }

    public LanServerLaunchResult InstallDesktopShortcut()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Fail("Desktop shortcuts are only supported on Windows.");
        }

        var root = FindProjectRoot();
        if (root is null)
        {
            return Fail("Could not find Start-MedReach-LAN.cmd next to this install. Use the copy on the outreach laptop checkout.");
        }

        var cmdPath = Path.Combine(root, "Start-MedReach-LAN.cmd");
        if (!File.Exists(cmdPath))
        {
            return Fail($"Missing launcher: {cmdPath}");
        }

        var shortcutPath = GetDesktopShortcutPath()
            ?? throw new InvalidOperationException("Desktop folder not found.");

        try
        {
            CreateShortcut(shortcutPath, cmdPath, root, "Start MedReach as an outreach LAN server");
            return new LanServerLaunchResult
            {
                Success = true,
                Message = "Desktop shortcut created: Start MedReach LAN. Double-click it whenever you need the outreach server.",
                ShortcutPath = shortcutPath
            };
        }
        catch (Exception ex)
        {
            return Fail($"Could not create desktop shortcut: {ex.Message}");
        }
    }

    public LanServerLaunchResult StartLanServer()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Fail("LAN start is only supported on Windows.");
        }

        var root = FindProjectRoot();
        if (root is null)
        {
            return Fail("Could not find Start-MedReach-LAN.cmd. Run it from the Renaissance.AspNet folder on the outreach laptop.");
        }

        var cmdPath = Path.Combine(root, "Start-MedReach-LAN.cmd");
        if (!File.Exists(cmdPath))
        {
            return Fail($"Missing launcher: {cmdPath}");
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = cmdPath,
                WorkingDirectory = root,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Normal
            });

            return new LanServerLaunchResult
            {
                Success = true,
                Message = "LAN server is starting in new windows. This browser tab may disconnect; reopen http://localhost:5281 when the windows appear."
            };
        }
        catch (Exception ex)
        {
            return Fail($"Could not start LAN server: {ex.Message}");
        }
    }

    private string? FindProjectRoot()
    {
        // Prefer walking up from the API content root (dotnet run / published local copy).
        foreach (var start in new[] { _env.ContentRootPath, AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                var cmd = Path.Combine(dir.FullName, "Start-MedReach-LAN.cmd");
                var ps1 = Path.Combine(dir.FullName, "start-lan.ps1");
                if (File.Exists(cmd) && File.Exists(ps1))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }
        }

        return null;
    }

    private static string? GetDesktopShortcutPath()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktop))
        {
            return null;
        }

        return Path.Combine(desktop, "Start MedReach LAN.lnk");
    }

    [SupportedOSPlatform("windows")]
    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description)
    {
        // WScript.Shell COM — available on Windows desktops without extra packages.
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell is not available on this machine.");
        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Could not create WScript.Shell.");
        try
        {
            var shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDirectory;
            shortcut.WindowStyle = 1;
            shortcut.Description = description;
            shortcut.Save();
            Marshal.FinalReleaseComObject(shortcut);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static LanServerLaunchResult Fail(string message) => new()
    {
        Success = false,
        Message = message
    };
}
