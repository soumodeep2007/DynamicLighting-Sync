using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace DynamicLightingSync;

public partial class App : System.Windows.Application
{
    private const string MutexName = "DynamicLightingSync_SingleInstance_Mutex";
    private const string RestoreEventName = "DynamicLightingSync_Restore_Event";

    private Mutex? _singleInstanceMutex;
    private bool _hasMutex;
    private EventWaitHandle? _restoreEvent;
    private ManualResetEventSlim? _exitSignal;
    private Thread? _restoreListenerThread;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(false, MutexName);
        try
        {
            _hasMutex = _singleInstanceMutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            _hasMutex = true;
        }

        if (!_hasMutex)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(RestoreEventName);
                existing.Set();
            }
            catch { }

            Shutdown();
            return;
        }

        _restoreEvent = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreEventName);
        _exitSignal = new ManualResetEventSlim(false);
        _restoreListenerThread = new Thread(ListenForRestoreSignal)
        {
            IsBackground = true,
            Name = "SingleInstanceRestoreListener"
        };
        _restoreListenerThread.Start();

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void ListenForRestoreSignal()
    {
        if (_restoreEvent == null || _exitSignal == null) return;
        WaitHandle[] handles = { _restoreEvent, _exitSignal.WaitHandle };

        while (true)
        {
            int idx = WaitHandle.WaitAny(handles);
            if (idx == 1) break; // Exit signaled
            if (idx == 0)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (MainWindow is MainWindow mw)
                        mw.RestoreFromTray();
                });
            }
        }
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DynamicLightingSync");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "crash.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\r\n\r\n");
        }
        catch { }

        e.Handled = true;
        System.Windows.MessageBox.Show(
            $"An unexpected error occurred and was logged to %LOCALAPPDATA%\\DynamicLightingSync\\crash.log:\n\n{e.Exception.Message}",
            "DynamicLighting Sync",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _exitSignal?.Set(); } catch { }
        try { _restoreEvent?.Dispose(); } catch { }
        try { _exitSignal?.Dispose(); } catch { }

        if (_hasMutex)
        {
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            _hasMutex = false;
        }
        try { _singleInstanceMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }
}
