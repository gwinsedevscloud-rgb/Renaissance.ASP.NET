namespace MedReach.Desktop;

internal static class Program
{
    /// <summary>The installer looks for this name to know that MedReach is open.</summary>
    private const string RunningName = "MedReachDesktop";

    [STAThread]
    private static void Main()
    {
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, RunningName + ".Show");
        using var running = new Mutex(true, RunningName, out var first);
        if (!first)
        {
            // Opened a second time: bring the window that is already there to the front.
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write("Unexpected: " + e.Exception);

        using var form = new MainForm();
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) =>
        {
            if (form.IsHandleCreated)
            {
                form.BeginInvoke(form.ComeForward);
            }
        }, null, Timeout.Infinite, false);
        Application.Run(form);
    }
}
