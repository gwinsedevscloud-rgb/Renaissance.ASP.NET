using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MedReach.Desktop;

internal sealed class MainForm : Form
{
    private static readonly Color Green = Color.FromArgb(0x0B, 0x8F, 0x4E), Ink = Color.FromArgb(0x1F, 0x2F, 0x28), Quiet = Color.FromArgb(0x5B, 0x6B, 0x63);

    private sealed record CloudState(bool Connected, bool Online, bool Refused, int Waiting, int Problems, DateTime? LastSentUtc);

    private sealed record Hello(List<string> Outreaches);

    private readonly Servers _servers = new();
    private readonly HttpClient _http = new() { BaseAddress = Places.Api, Timeout = TimeSpan.FromSeconds(8) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15_000 };
    private readonly NotifyIcon _tray;

    private readonly Panel _welcome = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly Label _title = new() { Text = "MedReach", ForeColor = Green, Font = new Font("Segoe UI", 26, FontStyle.Bold), AutoSize = false, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Label _step = new() { ForeColor = Ink, Font = new Font("Segoe UI", 11), AutoSize = false, TextAlign = ContentAlignment.TopCenter };
    private readonly ProgressBar _bar = new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25 };
    private readonly Button _retry = new() { Text = "Try again", AutoSize = true, Padding = new Padding(12, 4, 12, 4), Visible = false };
    private readonly Button _logs = new() { Text = "Open log files", AutoSize = true, Padding = new Padding(12, 4, 12, 4), Visible = false };

    private readonly StatusStrip _strip = new() { SizingGrip = false, BackColor = Color.White, Visible = false, ShowItemToolTips = true };
    private readonly ToolStripStatusLabel _sent = new() { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(8, 4, 16, 4) };
    private readonly ToolStripStatusLabel _tablets = new() { ForeColor = Quiet, Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _update = new() { IsLink = true, LinkColor = Green, Visible = false, Margin = new Padding(8, 4, 8, 4) };
    private readonly ToolStripDropDownButton _menu = new("Menu") { ShowDropDownArrow = true };

    private WebView2? _view;
    private bool _failed;
    private (Version Version, string Sha256)? _newer;
    private DateTime _lookedForUpdate;
    private bool _starting, _closing, _toldAboutTray;

    public MainForm()
    {
        Text = "MedReach";
        using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("medreach.ico")!)
        {
            Icon = new Icon(icon);
        }

        MinimumSize = new Size(900, 600);
        Size = new Size(1366, 860);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;

        _welcome.Controls.AddRange([_title, _step, _bar, _retry, _logs]);
        _welcome.Resize += (_, _) => Arrange();
        _retry.Click += async (_, _) => await StartAsync();
        _logs.Click += (_, _) => OpenFolder(Places.Logs);

        _menu.DropDownItems.Add("Show address for other computers", null, (_, _) => ShowAddresses());
        _menu.DropDownItems.Add("Open in web browser", null, (_, _) => OpenOutside(Places.Web));
        _menu.DropDownItems.Add(new ToolStripSeparator());
        _menu.DropDownItems.Add("Open backup folder", null, (_, _) => OpenFolder(Places.Backups));
        _menu.DropDownItems.Add("Open log files", null, (_, _) => OpenFolder(Places.Logs));
        _menu.DropDownItems.Add(new ToolStripSeparator());
        _menu.DropDownItems.Add($"Version {Updates.Current.ToString(3)}").Enabled = false;
        _strip.Items.AddRange([_sent, _tablets, _update, _menu]);
        _update.Click += async (_, _) => await UpdateAsync();

        Controls.Add(_welcome);
        Controls.Add(_strip);

        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Open MedReach", null, (_, _) => ComeForward());
        trayMenu.Items.Add("Close MedReach", null, (_, _) => { _closing = true; Close(); });
        _tray = new NotifyIcon { Icon = Icon, Text = "MedReach is running", ContextMenuStrip = trayMenu };
        _tray.DoubleClick += (_, _) => ComeForward();

        _timer.Tick += async (_, _) => await RefreshStatusAsync();
        _servers.Died += () => BeginInvoke(() => Fail("A part of MedReach stopped. Your records are safe."));
        Shown += async (_, _) => await StartAsync();
    }

    public void ComeForward()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Maximized;
        }

        _tray.Visible = false;
        Activate();
    }

    private void Arrange()
    {
        var width = Math.Min(560, _welcome.Width - 40);
        var left = (_welcome.Width - width) / 2;
        var top = Math.Max(20, _welcome.Height / 2 - 130);
        _title.SetBounds(left, top, width, 64);
        _step.SetBounds(left, top + 74, width, 76);
        _bar.SetBounds(left + width / 4, top + 156, width / 2, 6);
        _retry.Location = new Point(_welcome.Width / 2 - _retry.Width - 6, top + 160);
        _logs.Location = new Point(_welcome.Width / 2 + 6, top + 160);
    }

    private async Task StartAsync()
    {
        if (_starting)
        {
            return;
        }

        _starting = true;
        _failed = false;
        _retry.Visible = _logs.Visible = false;
        _bar.Visible = true;
        _welcome.Visible = true;
        Arrange();
        try
        {
            await _servers.StopAsync();
            await _servers.StartAsync(new Progress<string>(text => _step.Text = text), CancellationToken.None);
            // Tablets need this computer, so it does not go to sleep while MedReach is open.
            SetThreadExecutionState(0x80000000 | 0x1);
            await OpenPagesAsync();
            _strip.Visible = true;
            _timer.Start();
            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            Log.Write("Could not start: " + ex);
            Fail(ex is InvalidOperationException ? ex.Message : "MedReach could not start. Your records are safe.");
        }
        finally
        {
            _starting = false;
        }
    }

    private void Fail(string message)
    {
        if (_closing)
        {
            return;
        }

        _failed = true;
        _timer.Stop();
        _strip.Visible = false;
        if (_view is not null)
        {
            _view.Visible = false;
        }

        _step.Text = message;
        _bar.Visible = false;
        _retry.Visible = _logs.Visible = _welcome.Visible = true;
        Arrange();
    }

    private async Task OpenPagesAsync()
    {
        if (_view is null)
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Places.Home, "window"));
                var view = new WebView2 { Dock = DockStyle.Fill };
                Controls.Add(view);
                view.BringToFront();
                // The welcome stays in front until the first page is there, instead of an empty window.
                _welcome.BringToFront();
                await view.EnsureCoreWebView2Async(environment);
                var settings = view.CoreWebView2.Settings;
                // Several people share this computer, so nothing typed here is remembered.
                settings.IsPasswordAutosaveEnabled = settings.IsGeneralAutofillEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                view.CoreWebView2.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    OpenOutside(new Uri(e.Uri));
                };
                view.CoreWebView2.ProcessFailed += (_, _) => BeginInvoke(() => view.CoreWebView2.Navigate(Places.Web.ToString()));
                _view = view;
                var loaded = new TaskCompletionSource();
                view.CoreWebView2.NavigationCompleted += (_, _) => loaded.TrySetResult();
                view.CoreWebView2.Navigate(Places.Web.ToString());
                await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(30)));
                // Unless a part stopped meanwhile: then the welcome shows why.
                _welcome.Visible = _failed;
                return;
            }
            catch (WebView2RuntimeNotFoundException)
            {
                // Older Windows without Microsoft's browser part: everything still works in the normal browser.
                _step.Text = "MedReach is running and opened in your web browser. Keep this window open.";
                _bar.Visible = false;
                OpenOutside(Places.Web);
                return;
            }
        }

        _view!.CoreWebView2.Navigate(Places.Web.ToString());
        _view.Visible = true;
        _welcome.Visible = false;
    }

    private async Task RefreshStatusAsync()
    {
        try
        {
            if (await _http.GetFromJsonAsync<CloudState>("api/cloud-connection/state") is { } state)
            {
                (_sent.Text, _sent.ForeColor) = Describe(state);
            }

            var codes = (await _http.GetFromJsonAsync<Hello>("api/lan/hello"))?.Outreaches ?? [];
            _tablets.Text = codes.Count == 0
                ? "No outreach on this computer yet"
                : $"Tablets on this Wi-Fi: http://medreach-{codes[0].ToLowerInvariant()}.local:{Places.FieldPort}" + (codes.Count > 1 ? $"  (and {string.Join(", ", codes.Skip(1))})" : "");
            _tray.Text = _sent.Text.Length > 45 ? "MedReach is running" : "MedReach: " + _sent.Text;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            // Busy for a moment. The next look is in 15 seconds.
        }

        if (DateTime.UtcNow - _lookedForUpdate > TimeSpan.FromHours(6))
        {
            _lookedForUpdate = DateTime.UtcNow;
            _newer = await Updates.FindAsync();
            _update.Text = _newer is { } newer ? $"Update to version {newer.Version.ToString(3)}" : "";
            _update.Visible = _newer is not null;
        }
    }

    private static (string Text, Color Color) Describe(CloudState state)
    {
        var waiting = state.Waiting + state.Problems;
        var last = state.LastSentUtc is { } at ? $", last sent {DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime():h:mm tt}" : "";
        return state switch
        {
            { Refused: true } => ("The website does not accept this computer. See Upload to cloud", Color.Firebrick),
            { Connected: false } => (waiting == 0 ? "Not connected to the website" : $"Not connected to the website, {waiting} waiting", Color.DarkGoldenrod),
            { Online: false } => (waiting == 0 ? "No internet, nothing waiting" : $"No internet, {waiting} waiting{last}", Quiet),
            { Waiting: > 0 } => ($"Sending, {state.Waiting} waiting{last}", Color.RoyalBlue),
            { Problems: > 0 } => ($"{state.Problems} could not be sent. See Upload to cloud", Color.DarkGoldenrod),
            _ => ("All sent" + last, Green)
        };
    }

    private async Task UpdateAsync()
    {
        if (_newer is not { } newer || MessageBox.Show(this,
                "MedReach closes for a few minutes while it updates, and tablets cannot save to this computer during that time. All records are kept.\n\nUpdate now?",
                "Update MedReach", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _update.Enabled = false;
        _update.Text = "Downloading the update…";
        try
        {
            var file = await Updates.DownloadAsync(newer.Sha256);
            Updates.Install(file);
            _closing = true;
            Close();
        }
        catch (Exception ex)
        {
            Log.Write("Update: " + ex);
            MessageBox.Show(this, ex is InvalidOperationException ? ex.Message : "The update could not be downloaded. Check the internet and try again.", "Update MedReach");
            _update.Text = $"Update to version {newer.Version.ToString(3)}";
            _update.Enabled = true;
        }
    }

    private void ShowAddresses()
    {
        var addresses = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a.Address)
                && !a.Address.ToString().StartsWith("169.254."))
            .Select(a => a.Address.ToString()).ToList();
        MessageBox.Show(this, addresses.Count == 0
                ? "This computer is not on a Wi-Fi or network."
                : "On the same Wi-Fi, open one of these in a browser.\n\n" + string.Join("\n\n", addresses.Select(a =>
                    $"Tablets:  http://{a}:{Places.FieldPort}\nOther computers:  http://{a}:{Places.WebPort}")),
            "Addresses of this computer");
    }

    private static void OpenOutside(Uri address)
    {
        if (address.Scheme is "http" or "https" or "mailto")
        {
            Process.Start(new ProcessStartInfo(address.ToString()) { UseShellExecute = true });
        }
    }

    private static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !_closing && _strip.Visible)
        {
            var hide = new TaskDialogButton("Keep it running");
            var stop = new TaskDialogButton("Close MedReach");
            var answer = TaskDialog.ShowDialog(this, new TaskDialogPage
            {
                Caption = "MedReach",
                Heading = "Are tablets still working with this computer?",
                Text = "If you close MedReach, tablets keep their work until it is open again, and nothing more is sent to the website. "
                    + "You can also hide the window and keep it running.",
                Buttons = { hide, stop, TaskDialogButton.Cancel },
                DefaultButton = hide
            });
            if (answer != stop)
            {
                e.Cancel = true;
                if (answer == hide)
                {
                    Hide();
                    _tray.Visible = true;
                    if (!_toldAboutTray)
                    {
                        _toldAboutTray = true;
                        _tray.ShowBalloonTip(5000, "MedReach is still running", "Open it again from this icon.", ToolTipIcon.Info);
                    }
                }

                return;
            }
        }

        _closing = true;
        _timer.Stop();
        _tray.Visible = false;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SetThreadExecutionState(0x80000000);
        // Off the window's own thread, which would otherwise wait for itself.
        Task.Run(() => _servers.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(20));
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _timer.Dispose();
            _http.Dispose();
        }

        base.Dispose(disposing);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
