namespace PeripheralBattery.Tray.Windows;

internal static class Program
{
    private const string MutexName = @"Local\WirelessMouseBatteryHub";
    private const string ShowEventName = @"Local\WirelessMouseBatteryHub.Show";
    private const string ExitEventName = @"Local\WirelessMouseBatteryHub.Exit";

    /// <summary>
    /// Args: --startup (launched by Windows sign-in: stay in tray), --exit (ask a running instance to quit; used by the uninstaller).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--exit", StringComparer.OrdinalIgnoreCase)) return SignalExit();

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var isFirst);
        if (!isFirst)
        {
            // Second launch (e.g. from Start menu): bring the running instance's window up.
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show)) using (show) show.Set();
            return 0;
        }

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);

        ApplicationConfiguration.Initialize();
        System.Windows.Forms.Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        System.Windows.Forms.Application.ThreadException += (_, e) => ErrorLog.Write("ui", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write("fatal", (Exception)e.ExceptionObject);

        var context = new TrayAppContext(openWindow: !args.Contains("--startup", StringComparer.OrdinalIgnoreCase));
        var listener = new Thread(() =>
        {
            while (true)
            {
                var which = WaitHandle.WaitAny([showEvent, exitEvent]);
                if (which == 0) context.Post(context.ShowStatusWindow);
                else { context.Post(context.ExitThread); return; }
            }
        }) { IsBackground = true, Name = "single-instance listener" };
        listener.Start();

        System.Windows.Forms.Application.Run(context);
        mutex.ReleaseMutex();
        return 0;
    }

    private static int SignalExit()
    {
        if (!EventWaitHandle.TryOpenExisting(ExitEventName, out var exit)) return 0;
        using (exit) exit.Set();
        // Wait (bounded) until the running instance has released its mutex.
        if (Mutex.TryOpenExisting(MutexName, out var m))
        {
            using (m)
            {
                try
                {
                    if (m.WaitOne(TimeSpan.FromSeconds(10))) m.ReleaseMutex();
                }
                catch (AbandonedMutexException) { }
            }
        }
        return 0;
    }
}
