using System.Collections.ObjectModel;
using System.IO;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using FlipModel.Core;
using FlipModel.Views;

namespace FlipModel;

public sealed partial class MainWindow : Window
{
    private readonly TaskRunner _runner = new();
    private readonly ObservableCollection<string> _log = new();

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
        VersionText.Text = Version;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var settings = SettingsStore.Current;
        RestoreWindow(settings);
        LoadWindowIcon();

        ActivityLog.ItemsSource = _log;
        FlipView.TaskRequested += (_, e) => RunTask(e.TaskId, e.Payload);

        AppLog.Line += AppendLog;
        _runner.RunningChanged += running => Ui.Post(() => UpdateRunning(running));
        _runner.Completed += (label, ok) => Ui.Post(() =>
        {
            FlipView.RefreshSystemState();
            ActivityProgress.IsActive = false;
            ActivityStatusText.Text = ok ? "Finished: " + label : "Finished with issues: " + label;
            ActivityStatusDot.Fill = ok ? ThemeManager.Success : ThemeManager.Warning;
            ActivityDot.Fill = ok ? ThemeManager.Success : ThemeManager.Warning;
            ActivityDot.Visibility = Visibility.Visible;
        });

        Root.Loaded += (_, _) => UpdateTitleBarInset();
        Root.ActualThemeChanged += (_, _) =>
        {
            ThemeManager.Refresh(this);
            UpdateWebTheme();
            UpdateThemeGlyph();
        };
        Closed += Window_Closed;
        Activated += (_, e) =>
        {
            var active = e.WindowActivationState != WindowActivationState.Deactivated;
            // The animated background only runs while FlipModel has focus, so it never competes with a game.
            WebBackground.Animate = active && SettingsStore.Current.AnimatedBackground;
            if (active) FlipView.RefreshState();
        };

        ThemeManager.Apply(this, settings.Theme);
        UpdateWebTheme();
        UpdateThemeGlyph();
        UpdateActivityStatus();
    }

    private void RestoreWindow(AppSettings settings)
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = Math.Max(1.0, Win32.GetDpiForWindow(handle) / 96.0);
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var work = display.WorkArea;
        var width = (int)Math.Clamp(settings.WindowWidth * scale, 900 * scale, work.Width * 0.96);
        var height = (int)Math.Clamp(settings.WindowHeight * scale, 640 * scale, work.Height * 0.96);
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
            TitleActions.Margin = new Thickness(0, 0, inset + 8, 0);
        }
        catch { }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
        => ApplyTheme(ThemeManager.IsDark ? "light" : "dark");

    private void ApplyTheme(string theme)
    {
        SettingsStore.Current.Theme = theme;
        SettingsStore.Save();
        ThemeManager.Apply(this, theme);
        UpdateThemeGlyph();
    }

    private void UpdateWebTheme() => WebBackground.SetTheme(ThemeManager.IsDark);

    private void UpdateThemeGlyph()
    {
        ThemeGlyph.Glyph = ThemeManager.IsDark ? "\uE706" : "\uE708";
        ToolTipService.SetToolTip(ThemeButton, ThemeManager.IsDark ? "Switch to light" : "Switch to dark");
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 16, MinWidth = 380 };
        panel.Children.Add(new TextBlock { Text = "APPEARANCE", Style = (Style)Application.Current.Resources["SectionLabel"] });

        ContentDialog? dialog = null;
        var themes = new RadioButtons { MaxColumns = 3 };
        themes.Items.Add("System");
        themes.Items.Add("OLED black");
        themes.Items.Add("Gray white");
        themes.SelectedIndex = SettingsStore.Current.Theme switch { "dark" => 1, "light" => 2, _ => 0 };
        themes.SelectionChanged += (_, _) =>
        {
            var mode = themes.SelectedIndex switch { 1 => "dark", 2 => "light", _ => "system" };
            ApplyTheme(mode);
            if (dialog is not null) dialog.RequestedTheme = Root.RequestedTheme;
        };
        panel.Children.Add(themes);

        var animate = new ToggleSwitch
        {
            Header = "Animated background",
            IsOn = SettingsStore.Current.AnimatedBackground,
            OnContent = "On (pauses when FlipModel is not focused)",
            OffContent = "Off"
        };
        animate.Toggled += (_, _) =>
        {
            SettingsStore.Current.AnimatedBackground = animate.IsOn;
            SettingsStore.Save();
            WebBackground.Animate = animate.IsOn;
        };
        panel.Children.Add(animate);

        panel.Children.Add(new TextBlock
        {
            Text = "FlipModel writes every change locally and keeps a snapshot so it can be restored. Task logs live in the data folder.",
            Style = (Style)Application.Current.Resources["MutedText"]
        });

        var folders = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2, 0, 0) };
        var dataButton = new Button { Content = "Open data folder" };
        dataButton.Click += (_, _) => Win32.OpenFolder(Paths.DataDir);
        var logButton = new Button { Content = "Open logs" };
        logButton.Click += (_, _) => Win32.OpenFolder(Paths.LogDir);
        var backupButton = new Button { Content = "Open registry backups" };
        backupButton.Click += (_, _) => Win32.OpenFolder(Paths.BackupDir);
        folders.Children.Add(dataButton);
        folders.Children.Add(logButton);
        folders.Children.Add(backupButton);
        panel.Children.Add(folders);

        panel.Children.Add(new TextBlock
        {
            Text = "Flip flags are undocumented. Verify results with PresentMon and restore the previous value if a game stutters, flickers or shows a black screen.",
            Style = (Style)Application.Current.Resources["SmallText"]
        });

        panel.Children.Add(new TextBlock
        {
            Text = "FlipModel " + Version + "  ·  WinUI 3  ·  .NET 10  ·  GPLv3",
            Style = (Style)Application.Current.Resources["SmallText"],
            Margin = new Thickness(0, 4, 0, 0)
        });

        dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = "Settings",
            Content = panel,
            CloseButtonText = "Done",
            DefaultButton = ContentDialogButton.Close
        };
        await dialog.ShowAsync();
    }

    private void Activity_Click(object sender, RoutedEventArgs e)
    {
        ActivitySplit.IsPaneOpen = !ActivitySplit.IsPaneOpen;
        if (ActivitySplit.IsPaneOpen) ActivityDot.Visibility = Visibility.Collapsed;
    }

    private void CloseActivity_Click(object sender, RoutedEventArgs e) => ActivitySplit.IsPaneOpen = false;

    private void UpdateRunning(bool running)
    {
        ActivityProgress.IsActive = running;
        UpdateActivityStatus();
        if (running)
        {
            ActivityDot.Fill = ThemeManager.Accent;
            ActivityDot.Visibility = Visibility.Visible;
        }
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
            ActivitySplit.IsPaneOpen = true;
            AppendLog("A task is already running. Wait for it to finish.");
            FlipView.RefreshSystemState();
            return;
        }
        ActivitySplit.IsPaneOpen = true;
        ActivityDot.Visibility = Visibility.Collapsed;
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
