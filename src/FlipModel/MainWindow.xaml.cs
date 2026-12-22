using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using FlipModel.Core;
using FlipModel.Views;

namespace FlipModel;

public sealed partial class MainWindow : Window
{
    private readonly TaskRunner _runner = new();
    private readonly ObservableCollection<string> _log = new();
    private static readonly string[] ThemeModes = ["system", "light", "dark", "oled"];
    private bool _active;

    public static string Version
    {
        get
        {
            var v = typeof(MainWindow).Assembly.GetName().Version;
            return v is null ? "" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = "FlipModel";
        VersionText.Text = "v" + Version;
        AboutText.Text = "FlipModel " + Version + "  ·  WinUI 3  ·  .NET 10  ·  GPLv3";

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var settings = SettingsStore.Current;
        RestoreWindow(settings);
        LoadWindowIcon();

        ActivityLog.ItemsSource = _log;
        SystemView.TaskRequested += (_, e) => RunTask(e.TaskId, e.Payload);

        AppLog.Line += AppendLog;
        _runner.RunningChanged += running => Ui.Post(() => UpdateRunning(running));
        _runner.Completed += (label, ok) => Ui.Post(() =>
        {
            SystemView.Refresh();
            ActivityProgress.IsActive = false;
            ActivityStatusText.Text = ok ? "Finished: " + label : "Finished with issues: " + label;
            ActivityStatusDot.Fill = ok ? ThemeManager.Success : ThemeManager.Warning;
            ShowActivityDot(ok ? ThemeManager.Success : ThemeManager.Warning);
        });

        Root.Loaded += (_, _) => UpdateTitleBarInset();
        ThemeManager.Changed += UpdateWeb;
        Win32.OnColorsChanged(WinRT.Interop.WindowNative.GetWindowHandle(this),
            () => DispatcherQueue.TryEnqueue(() => ThemeManager.Refresh(this)));
        Closed += Window_Closed;
        Activated += (_, e) =>
        {
            _active = e.WindowActivationState != WindowActivationState.Deactivated;
            UpdateWeb();
            if (!_active) return;
            SystemView.Refresh();
            FlipView.RefreshState();
        };

        ThemeManager.Apply(this, settings.Theme);
        ThemeBox.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeModes, settings.Theme));
        ThemeBox.SelectionChanged += (_, _) => ApplyTheme(ThemeModes[ThemeBox.SelectedIndex]);
        AnimateToggle.IsOn = settings.AnimatedBackground;
        AnimateToggle.Toggled += (_, _) =>
        {
            SettingsStore.Current.AnimatedBackground = AnimateToggle.IsOn;
            SettingsStore.Save();
            UpdateWeb();
        };
        UpdateActivityStatus();
    }

    private void RestoreWindow(AppSettings settings)
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = Math.Max(1.0, Win32.GetDpiForWindow(handle) / 96.0);
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var work = display.WorkArea;
        // Min over Max, not Clamp: at 200% on a 1080p screen the smallest size is larger than the screen.
        var width = (int)Math.Min(Math.Max(settings.WindowWidth, 900) * scale, work.Width * 0.96);
        var height = (int)Math.Min(Math.Max(settings.WindowHeight, 640) * scale, work.Height * 0.96);
        AppWindow.Resize(new SizeInt32(width, height));
        AppWindow.Move(new PointInt32(
            work.X + Math.Max(0, (work.Width - width) / 2),
            work.Y + Math.Max(0, (work.Height - height) / 2)));
        if (settings.WindowMaximized && AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.Maximize();
    }

    private void LoadWindowIcon()
    {
        try
        {
            var path = Path.Combine(Paths.DataDir, "app.ico");
            var bytes = Res.LoadBytes("app.ico");
            if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length) File.WriteAllBytes(path, bytes);
            AppWindow.SetIcon(path);
        }
        catch { }
    }

    private void UpdateTitleBarInset()
    {
        try
        {
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var scale = Math.Max(1.0, Win32.GetDpiForWindow(handle) / 96.0);
            var inset = Math.Max(138.0, AppWindow.TitleBar.RightInset / scale);
            GitHubButton.Margin = new Thickness(0, 0, inset, 0);
        }
        catch { }
    }

    private void GitHub_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/neonekki/FlipModelSwitcher") { UseShellExecute = true }); } catch { }
    }

    private void ApplyTheme(string theme)
    {
        SettingsStore.Current.Theme = theme;
        SettingsStore.Save();
        ThemeManager.Apply(this, theme);
    }

    // The animated background only runs while FlipModel has focus, so it never competes with a game.
    private void UpdateWeb()
    {
        WebBackground.Visibility = ThemeManager.IsOled ? Visibility.Visible : Visibility.Collapsed;
        WebBackground.Animate = _active && ThemeManager.IsOled && SettingsStore.Current.AnimatedBackground;
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        FlipView.Visibility = args.SelectedItemContainer == GamesItem ? Visibility.Visible : Visibility.Collapsed;
        SystemView.Visibility = args.SelectedItemContainer == SystemItem ? Visibility.Visible : Visibility.Collapsed;
        ActivityView.Visibility = args.SelectedItemContainer == ActivityItem ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = args.SelectedItemContainer == SettingsItem ? Visibility.Visible : Visibility.Collapsed;
        if (args.SelectedItemContainer == ActivityItem) ActivityDot.Visibility = Visibility.Collapsed;
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Nav.SelectedItem = GamesItem;
        FlipView.UpdateLayout(); // a page that was just shown cannot take focus before layout
        FlipView.FocusSearch();
    }

    private void Rescan_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        FlipView.Rescan();
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) => Win32.OpenFolder(Paths.DataDir);

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e) => Win32.OpenFolder(Paths.BackupDir);

    private void UpdateRunning(bool running)
    {
        ActivityProgress.IsActive = running;
        UpdateActivityStatus();
        if (running) ShowActivityDot(ThemeManager.Accent);
    }

    private void ShowActivityDot(Brush brush)
    {
        ActivityDot.Background = brush;
        ActivityDot.Visibility = ActivityView.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateActivityStatus()
    {
        ActivityStatusText.Text = _runner.IsRunning ? "Task running" : "Idle";
        ActivityStatusDot.Fill = _runner.IsRunning ? ThemeManager.Accent : ThemeManager.Muted;
    }

    private void AppendLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        Ui.Post(() =>
        {
            _log.Add(line);
            while (_log.Count > 1200) _log.RemoveAt(0);
            if (_log.Count > 0)
            {
                var last = _log[^1];
                DispatcherQueue.TryEnqueue(() => ActivityLog.ScrollIntoView(last));
            }
        });
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => _log.Clear();

    private void OpenLogFolder_Click(object sender, RoutedEventArgs e) => Win32.OpenFolder(Paths.LogDir);

    private async void History_Click(object sender, RoutedEventArgs e) => await FlipPage.ShowHistoryAsync(Root.XamlRoot);

    private void RunTask(string id, Dictionary<string, string> payload)
    {
        if (_runner.IsRunning)
        {
            Nav.SelectedItem = ActivityItem;
            AppendLog("A task is already running. Wait for it to finish.");
            SystemView.Refresh();
            return;
        }
        Nav.SelectedItem = ActivityItem;
        ActivityProgress.IsActive = true;
        ActivityStatusText.Text = "Starting: " + (TaskCatalog.Get(id)?.Label ?? id);
        ActivityStatusDot.Fill = ThemeManager.Accent;
        _ = _runner.RunAsync(id, payload);
    }

    private void Window_Closed(object sender, WindowEventArgs args)
    {
        var settings = SettingsStore.Current;
        var maximized = AppWindow.Presenter is OverlappedPresenter presenter
                        && presenter.State == OverlappedPresenterState.Maximized;
        settings.WindowMaximized = maximized;
        if (!maximized)
        {
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var scale = Math.Max(1.0, Win32.GetDpiForWindow(handle) / 96.0);
            var size = AppWindow.Size;
            if (size.Width > 0) settings.WindowWidth = size.Width / scale;
            if (size.Height > 0) settings.WindowHeight = size.Height / scale;
        }
        // No FlipStore.Save here: every action saves as it goes, and a save now could overwrite
        // state written by the elevated child or another FlipModel window.
        SettingsStore.Save();
    }
}
