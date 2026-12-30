using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AirPlayServer;

public partial class App : Application
{
    internal const string ProductName = AppBranding.AppName;

    private const int LogPathBytes = 1024;
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FatalQuitTimeout = TimeSpan.FromSeconds(10);

    private static bool debugLogging;
    internal static string? DebugLogPath { get; private set; }

    // 同じポート（5001 / 7001）を使うため多重起動を防止する。
    private Mutex? instanceMutex;
    private EventWaitHandle? activateEvent;
    private EventWaitHandle? activatedEvent;
    private RegisteredWaitHandle? activateWait;
    private int fatalErrorShown;

    private static ImageSource? appIconSource;
    private static ImageSource? brandImageSource;

    internal static ImageSource? AppIconSource
    {
        get
        {
            if (appIconSource != null)
            {
                return appIconSource;
            }
            try
            {
                BitmapImage img = new(new Uri("pack://application:,,,/iCasting.ico"));
                img.Freeze();
                appIconSource = img;
            }
            catch (Exception)
            {
            }
            return appIconSource;
        }
    }

    internal static ImageSource? BrandImageSource
    {
        get
        {
            if (brandImageSource != null)
            {
                return brandImageSource;
            }
            try
            {
                BitmapImage img = new();
                img.BeginInit();
                img.UriSource = new Uri("pack://application:,,,/Assets/iCasting.png");
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                brandImageSource = img;
            }
            catch (Exception)
            {
            }
            return brandImageSource;
        }
    }

    internal static bool OpenExternal(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    internal static string CurrentTheme { get; private set; } = "system";

    internal static bool? IsForcedDarkTheme => CurrentTheme switch
    {
        "dark" => true,
        "light" => false,
        _ => null,
    };

    internal static void ApplyAppTheme(string theme)
    {
        CurrentTheme = theme is "dark" or "light" ? theme : "system";
        if (Current != null)
        {
#pragma warning disable WPF0001 // WPF Fluent ThemeMode is marked experimental in .NET 10; matches App.xaml ThemeMode="System".
            Current.ThemeMode = CurrentTheme switch
            {
                "dark" => ThemeMode.Dark,
                "light" => ThemeMode.Light,
                _ => ThemeMode.System,
            };
#pragma warning restore WPF0001
            foreach (Window w in Current.Windows)
            {
                nint h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (h != 0)
                {
                    Win32.ApplyModernWindowFrame(h, applyMica: w is not AirPlayServer.MainWindow, forceDark: IsForcedDarkTheme);
                }
            }
        }
    }

    internal static void LogError(string category, object error)
    {
        if (debugLogging)
        {
            Native.DebugWrite(category, error.ToString() ?? "");
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 数値フォーマットや INI 解析はロケールに依存させない。
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        InstallExceptionHandlers();
        Start(e.Args);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        activateWait?.Unregister(null);
        activateEvent?.Dispose();
        activatedEvent?.Dispose();
        instanceMutex?.Dispose();
        base.OnExit(e);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel)
        {
            (MainWindow as MainWindow)?.Quit();
        }
    }

    private async void Start(string[] args)
    {
        bool tray = HasFlag(args, "--tray");
        bool forceSetup = HasFlag(args, "--setup");
        if (!ClaimInstance(quiet: tray))
        {
            Shutdown();
            return;
        }
        if (!StartDebugLog(args))
        {
            Shutdown(1);
            return;
        }

        string hostName = GetHostName();
        Settings settings = Settings.Load();
        ApplyAppTheme(settings.AppTheme);
        DiagnosticSnapshot diagnostics = await EnvironmentDiagnostics.RunAsync(
            Environment.ProcessPath, settings.IgnoredVpnAdapters);

        // 初回起動時・--setup 引数指定時・必須の Bonjour に問題がある場合は 4 ステップセットアップを表示。
        if (!tray && (forceSetup || !settings.OnboardingCompleted || !diagnostics.BonjourOk))
        {
            SetupWindow setup = new(diagnostics, settings, hostName, isStartupFlow: true);
            setup.ShowDialog();
            if (!setup.CanProceed)
            {
                Shutdown(1);
                return;
            }
            diagnostics = setup.LatestSnapshot;
            if (!settings.OnboardingCompleted)
            {
                settings.OnboardingCompleted = true;
                settings.TrySave(out _);
            }
        }
        else if (tray && !diagnostics.BonjourOk)
        {
            // 自動起動（トレイ常駐）時に Bonjour が利用不可なら無理に起動せず通知して終了。
            MessageBox.Show(
                "Apple Bonjour が見つからないか、サービスが停止しているため起動できませんでした。\n\n" +
                $"{ProductName} を通常起動して環境チェック画面から設定してください。",
                ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }

        MainWindow window = new(settings, hostName, diagnostics);
        MainWindow = window;
        if (!window.StartReceiver())
        {
            MessageBox.Show(
                "AirPlay 受信エンジンを開始できませんでした。\n" +
                "他のアプリがポート 5001 / 7001 を使用していないか確認してください。",
                ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
            window.Quit(1);
            return;
        }

        EventWaitHandle shown = activatedEvent!;
        activateWait = ThreadPool.RegisterWaitForSingleObject(activateEvent!,
            (_, _) => window.Dispatcher.BeginInvoke(() =>
            {
                if (!window.IsQuitting)
                {
                    window.ShowFromTray();
                    shown.Set();
                }
            }), null, Timeout.Infinite, false);

        if (HasFlag(args, "--minimized"))
        {
            window.WindowState = WindowState.Minimized;
        }
        else if (HasFlag(args, "--maximized"))
        {
            window.WindowState = WindowState.Maximized;
        }
        if (!tray)
        {
            window.Show();
        }
    }

    private static bool HasFlag(string[] args, string flag)
    {
        return Array.IndexOf(args, flag) >= 0;
    }

    private bool ClaimInstance(bool quiet)
    {
        string problem;
        try
        {
            instanceMutex = new Mutex(true, AppBranding.InstanceMutexName, out bool first);
            if (first)
            {
                activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppBranding.ActivateEventName);
                activatedEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppBranding.ActivatedEventName);
                return true;
            }
            if (quiet || ActivateRunningInstance())
            {
                return false;
            }
            problem = $"{ProductName} はすでに起動していますが、応答がありません。\n\n" +
                $"タスクマネージャーから {AppBranding.ExecutableName} を終了してから、もう一度起動してください。";
        }
        catch (UnauthorizedAccessException)
        {
            if (quiet)
            {
                return false;
            }
            problem = $"{ProductName} はすでに管理者権限で起動しているため、前面に表示できませんでした。\n\n" +
                "通知領域（システムトレイ）のアイコンから開いてください。";
        }
        MessageBox.Show(problem, ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private static bool ActivateRunningInstance()
    {
        if (!EventWaitHandle.TryOpenExisting(AppBranding.ActivateEventName, out EventWaitHandle? activate))
        {
            return false;
        }
        using (activate)
        {
            if (!EventWaitHandle.TryOpenExisting(AppBranding.ActivatedEventName, out EventWaitHandle? activated))
            {
                activate.Set();
                return true;
            }
            using (activated)
            {
                activated.Reset();
                activate.Set();
                return activated.WaitOne(ActivationTimeout);
            }
        }
    }

    private static bool StartDebugLog(string[] args)
    {
        bool requested = HasFlag(args, "--debug") || HasFlag(args, "/debug");
        string? logPath;
        try
        {
            logPath = StartNativeLog(requested ? string.Join(" ", args) : "");
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            string architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
            MessageBox.Show(
                "AirPlayCore.dll または依存ファイルが読み込めなかったため起動できません。\n\n" +
                "ZIP を展開したフォルダ内のファイルがすべて揃っているか確認してください。\n" +
                $"解決しない場合は Microsoft Visual C++ 再頒布可能パッケージ ({architecture}) をインストールしてください。\n\n{e.Message}",
                ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        if (logPath != null)
        {
            debugLogging = true;
            DebugLogPath = logPath;
            MessageBox.Show("デバッグログが有効になりました。\n\n出力先:\n" + logPath,
                ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else if (requested)
        {
            MessageBox.Show("デバッグログが指定されましたが、ログファイルを作成できませんでした。\n\n" +
                "%LOCALAPPDATA% への書き込み権限を確認してください。",
                ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        return true;
    }

    private static unsafe string? StartNativeLog(string commandLine)
    {
        byte* path = stackalloc byte[LogPathBytes];
        return Native.DebugStart(commandLine, path, LogPathBytes) != 0 ? Marshal.PtrToStringUTF8((nint)path) : null;
    }

    private void InstallExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Fail(args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => FailOffDispatcher(args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("task", args.Exception);
            args.SetObserved();
        };
    }

    private void Fail(object error)
    {
        WriteCrashLog(error);
        LogError("crash", error);
        if (MainWindow is MainWindow { IsQuitting: true } || Interlocked.Exchange(ref fatalErrorShown, 1) != 0)
        {
            return;
        }
        MessageBox.Show(FatalMessage(error), ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
        if (MainWindow is MainWindow window)
        {
            window.Quit(1);
        }
        else
        {
            Shutdown(1);
        }
    }

    private void FailOffDispatcher(object error)
    {
        if (Dispatcher.CheckAccess())
        {
            Fail(error);
            return;
        }
        WriteCrashLog(error);
        LogError("crash", error);
        if (Interlocked.Exchange(ref fatalErrorShown, 1) != 0)
        {
            return;
        }
        MessageBox.Show(FatalMessage(error), ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
        Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.Quit(1)).Wait(FatalQuitTimeout);
    }

    private static void WriteCrashLog(object error)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppBranding.SettingsFolderName);
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "crash.log");
            string entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}]\n{error}\n\n";
            File.AppendAllText(logPath, entry);
        }
        catch (Exception)
        {
        }
    }

    private static string FatalMessage(object error)
    {
        string detail;
        if (error is Exception exception)
        {
            Exception inner = exception;
            while (inner.InnerException != null)
            {
                inner = inner.InnerException;
            }
            detail = inner != exception
                ? $"{exception.GetType().Name}: {exception.Message}\n原因: {inner.GetType().Name}: {inner.Message}"
                : $"{exception.GetType().Name}: {exception.Message}";
        }
        else
        {
            detail = error.ToString() ?? "";
        }
        return $"問題が発生したため、{ProductName} を終了します。\n\n{detail}\n\n詳細は %APPDATA%\\{AppBranding.SettingsFolderName}\\crash.log に保存されました。";
    }

    private static string GetHostName()
    {
        string name = "";
        try
        {
            name = Dns.GetHostName();
        }
        catch (SocketException)
        {
        }
        if (name.Length == 0)
        {
            name = Environment.MachineName;
        }
        return name.Length > 0 ? name : Settings.FallbackReceiverName;
    }
}
