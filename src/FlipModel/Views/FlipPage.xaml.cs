using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using FlipModel.Core;
using FlipModel.Flip;

namespace FlipModel.Views;

public sealed partial class FlipPage : UserControl
{
    private bool _scanning;
    private bool _busy;
    private bool _loaded;

    public List<FlipMode> Modes { get; } = FlipModes.All;
    public ObservableCollection<GameVm> Games { get; } = new();
    public ObservableCollection<GameVm> VisibleGames { get; } = new();

    public FlipPage()
    {
        InitializeComponent();
        DataContext = this;
        BuildGuide();
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            SelectInitialMode();
            await ScanAsync();
        };
    }

    private void SelectInitialMode()
    {
        var index = Math.Max(0, Modes.FindIndex(m => m.Id == "indep"));
        ModeChoices.SelectedIndex = index;
        UpdateModeDetails(Modes[index]);
    }

    private void SetStatus(string text, Brush brush)
    {
        StatusText.Text = text;
        StatusDot.Fill = brush;
        ToolTipService.SetToolTip(StatusText, text);
    }

    /// <summary>Shows a progress line in the footer and records it in the Activity page and session log.</summary>
    private void Report(string line)
    {
        AppLog.Write(line);
        Ui.Post(() => SetStatus(line, ThemeManager.Muted));
    }

    private void UpdateModeDetails(FlipMode? mode = null)
    {
        mode ??= ModeChoices.SelectedItem as FlipMode;
        if (mode is null) return;
        DetailName.Text = mode.Name;
        DetailHex.Text = string.IsNullOrEmpty(mode.Hex) ? "hex" : mode.Hex;
        DetailAbout.Text = mode.About;
        DetailEvidence.Text = mode.Evidence;
        RiskText.Text = mode.Risky ? "Unverified. " + mode.Note + "." : "";
        RiskNote.Visibility = mode.Risky ? Visibility.Visible : Visibility.Collapsed;
        CustomHexBox.Visibility = mode.Id == "custom" ? Visibility.Visible : Visibility.Collapsed;
        // Independent Flip is reached through fullscreen optimizations, so disabling them would defeat it.
        FsoCheck.IsChecked = mode.Fso;
        ValidateCustom();
    }

    private void Mode_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateModeDetails();

    private void CustomHex_TextChanged(object sender, TextChangedEventArgs e) => ValidateCustom();

    private bool ValidateCustom()
    {
        var ok = ModeChoices.SelectedItem is not FlipMode { Id: "custom" } || FlipModes.TryParseCustom(CustomHexBox.Text, out _);
        CustomHexBox.Description = ok ? "" : "Enter a hex value from 1 to FFFF.";
        UpdateSelection();
        return ok;
    }

    private void BuildGuide()
    {
        foreach (var (name, about) in FlipModes.Guide)
        {
            GuidePanel.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            GuidePanel.Children.Add(new TextBlock { Text = about, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Muted });
        }
    }

    /// <summary>Re-reads registry state and running games, for example when the window regains focus.</summary>
    public void RefreshState()
    {
        if (!_loaded || _busy || _scanning) return;
        LoadFlags();
        if (ChangedOnly.IsChecked == true) RefreshVisible();
    }

    // ---------------------------------------------------------------- scan

    private async Task ScanAsync()
    {
        if (_scanning) return;
        _scanning = true;
        UpdateSelection();
        SetStatus("Scanning installed games...", ThemeManager.Muted);

        var keep = Games.Where(g => g.Selected).Select(g => g.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = SettingsStore.Current.AddedExes.ToList();

        try
        {
            var vms = await Task.Run(() => BuildGames(added));
            Games.Clear();
            foreach (var vm in vms)
            {
                vm.Selected = keep.Contains(vm.Path);
                vm.PropertyChanged += Game_PropertyChanged;
                Games.Add(vm);
            }

            LoadFlags();
            RefreshVisible();
            var icons = Games.Select(g => g.IconPath).ToList();
            _ = Task.Run(() => IconCache.Prune(icons));
            SetStatus(Games.Count == 0
                ? "No installed games were found. Add an executable by hand."
                : Games.Count + " game(s) found. Select the ones to change, then Apply.",
                Games.Count == 0 ? ThemeManager.Warning : ThemeManager.Muted);

            await Task.WhenAll(Games.ToList().Select(async game =>
            {
                var image = await IconCache.LoadAsync(game.IconPath);
                if (image is not null) game.Icon = image;
            }));
            _ = DetectDx12Async(Games.ToList());
        }
        catch (Exception ex)
        {
            SetStatus("Scan failed: " + ex.Message, ThemeManager.Danger);
        }
        finally
        {
            _scanning = false;
            UpdateSelection();
        }
    }

    /// <summary>Marks games that can render with DirectX 12, with or without a DirectX 11 path. Runs after the list shows; results are cached.</summary>
    private static async Task DetectDx12Async(List<GameVm> games)
    {
        foreach (var game in games)
        {
            var path = game.Path;
            (game.Dx12, game.Dx12Now) = await Task.Run(() => Dx12Detector.Detect(path));
        }
        await Task.Run(Dx12Detector.Save);
    }

    private static List<GameVm> BuildGames(List<string> added)
    {
        var merged = new Dictionary<string, GameInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in GameScanner.GetInstalledGames()) merged.TryAdd(game.Path, game);
        foreach (var path in added)
            if (File.Exists(path)) merged[path] = new GameInfo(GameScanner.FriendlyName(path), "Added", path);
        foreach (var entry in FlipStore.Current.Entries)
            if (File.Exists(entry.ExePath)) merged.TryAdd(entry.ExePath, new GameInfo(GameScanner.FriendlyName(entry.ExePath), "Tracked", entry.ExePath));

        return merged.Values
            .OrderBy(g => g.Game, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Path, StringComparer.OrdinalIgnoreCase)
            .Select(info => new GameVm(info) { IconPath = IconCache.PathFor(info.Path) })
            .ToList();
    }

    private void LoadFlags()
    {
        var flags = FlipEngine.ReadRegistryMap();
        var userLayers = FlipEngine.ReadLayerMap(false);
        var allLayers = FlipEngine.ReadLayerMap(true);
        HashSet<string> running;
        try { running = Win32.RunningExePaths(); } catch { running = new(); }

        foreach (var game in Games)
        {
            var parts = new List<string>();
            if (flags.TryGetValue(game.Path, out var entry) && entry.Flags is int value)
                parts.Add(FlipModes.ByFlags(value)?.ShortName ?? "0x" + value.ToString("X"));

            var allTokens = FlipEngine.SplitTokens(allLayers.GetValueOrDefault(game.Path));
            var tokens = FlipEngine.SplitTokens(userLayers.GetValueOrDefault(game.Path)).Concat(allTokens).ToList();
            if (tokens.Contains(FlipEngine.TokenFso, StringComparer.OrdinalIgnoreCase)) parts.Add("FSO off");
            if (tokens.Contains(FlipEngine.TokenDpi, StringComparer.OrdinalIgnoreCase)) parts.Add("DPI");
            if (allTokens.Contains(FlipEngine.TokenFso, StringComparer.OrdinalIgnoreCase)
                || allTokens.Contains(FlipEngine.TokenDpi, StringComparer.OrdinalIgnoreCase)) parts.Add("All users");

            game.Tracked = FlipStore.Tracked(game.Path) is not null;
            game.Flags = string.Join("  ·  ", parts);
            game.Running = running.Contains(game.Path);
            game.Registered = entry is not null;
        }
        UpdateTracked();
    }

    private void UpdateTracked()
    {
        var count = Games.Count(g => g.Tracked);
        TrackedText.Text = count + " managed";
        TrackedPill.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- filtering + selection

    private void RefreshVisible()
    {
        var query = (SearchBox.Text ?? "").Trim();
        var changedOnly = ChangedOnly.IsChecked == true;
        VisibleGames.Clear();
        foreach (var game in Games)
        {
            if (changedOnly && !game.Tracked && game.Flags.Length == 0) continue;
            if (query.Length == 0
                || game.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || game.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                || game.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                VisibleGames.Add(game);
            }
        }

        GameCountText.Text = VisibleGames.Count == Games.Count
            ? Games.Count + " found"
            : VisibleGames.Count + " of " + Games.Count;
        EmptyTitle.Text = Games.Count == 0 ? "No games found" : "No matches";
        EmptyState.Visibility = VisibleGames.Count == 0 && !_scanning ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => RefreshVisible();

    private void ChangedOnly_Click(object sender, RoutedEventArgs e) => RefreshVisible();

    private void UpdateSelection()
    {
        if (SelectionText is null) return;
        var selected = Games.Count(g => g.Selected);
        SelectionText.Text = selected == 0
            ? "No games selected"
            : selected + (selected == 1 ? " game selected" : " games selected");
        ApplyButton.Content = selected > 0 ? "Apply to " + selected : "Apply";

        var idle = !_busy && !_scanning;
        var customOk = string.IsNullOrEmpty(CustomHexBox.Description as string);
        ApplyButton.IsEnabled = selected > 0 && idle && customOk;
        RestoreButton.IsEnabled = selected > 0 && idle;
        DeleteAllButton.IsEnabled = selected > 0 && idle;
        SelectAllButton.IsEnabled = VisibleGames.Count > 0 && idle;
        ClearButton.IsEnabled = selected > 0 && idle;
        RefreshButton.IsEnabled = idle;
        AddButton.IsEnabled = idle;
        ModeChoices.IsEnabled = !_busy;
        FsoCheck.IsEnabled = !_busy;
        DpiCheck.IsEnabled = !_busy;
        AllUsersCheck.IsEnabled = !_busy;
        GameList.IsEnabled = !_busy;
        BusyRing.IsActive = _busy || _scanning;
    }

    private void Game_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameVm.Selected)) UpdateSelection();
    }

    private void GameList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameVm game) game.Selected = !game.Selected;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    private async void AddExe_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        picker.FileTypeFilter.Add(".exe");
        if (App.MainWindow is not null)
            WinRT.Interop.InitializeWithWindow.Initialize(picker,
                WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        var added = 0;
        foreach (var file in files)
        {
            var path = file.Path;
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (Games.FirstOrDefault(g => g.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                existing.Selected = true;
                continue;
            }
            if (!SettingsStore.Current.AddedExes.Contains(path, StringComparer.OrdinalIgnoreCase))
                SettingsStore.Current.AddedExes.Add(path);
            var (name, iconPath) = await Task.Run(() => (GameScanner.FriendlyName(path), IconCache.PathFor(path)));
            var vm = new GameVm(new GameInfo(name, "Added", path)) { Selected = true, IconPath = iconPath };
            vm.PropertyChanged += Game_PropertyChanged;
            Games.Add(vm);
            vm.Icon = await IconCache.LoadAsync(iconPath);
            added++;
        }
        SettingsStore.Save();

        LoadFlags();
        RefreshVisible();
        if (added > 0) SetStatus(added + " executable(s) added.", ThemeManager.Muted);
        await DetectDx12Async(Games.Where(g => g.Source == "Added").ToList());
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var game in VisibleGames) game.Selected = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var game in Games) game.Selected = false;
    }

    public void FocusSearch() => SearchBox.Focus(FocusState.Keyboard);

    public async void Rescan()
    {
        if (!_busy) await ScanAsync();
    }

    // ---------------------------------------------------------------- row menu

    private static GameVm? RowGame(object sender) => (sender as FrameworkElement)?.DataContext as GameVm;

    private void RowMenu_Opening(object sender, object e)
    {
        // Flyout items do not reliably inherit the row's DataContext, so hand it over from the target.
        if (sender is not MenuFlyout { Target.DataContext: GameVm game } menu) return;
        foreach (var item in menu.Items)
        {
            item.DataContext = game;
            if (item.Tag as string == "remove")
                item.Visibility = game.Source == "Added" ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (RowGame(sender) is not { } game || !File.Exists(game.Path)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + game.Path + "\"") { UseShellExecute = true }); } catch { }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (RowGame(sender) is not { } game) return;
        var data = new DataPackage();
        data.SetText(game.Path);
        Clipboard.SetContent(data);
        SetStatus("Copied the path of " + game.Name + ".", ThemeManager.Muted);
    }

    private async void History_Click(object sender, RoutedEventArgs e)
    {
        if (RowGame(sender) is { } game) await ShowHistoryAsync(XamlRoot, game.Path, game.Name);
    }

    private void RemoveFromList_Click(object sender, RoutedEventArgs e)
    {
        if (RowGame(sender) is not { Source: "Added" } game) return;
        SettingsStore.Current.AddedExes.RemoveAll(p => p.Equals(game.Path, StringComparison.OrdinalIgnoreCase));
        SettingsStore.Save();
        // A game FlipModel still manages stays listed, so its values can be restored.
        if (game.Tracked) return;
        game.PropertyChanged -= Game_PropertyChanged;
        Games.Remove(game);
        RefreshVisible();
        UpdateTracked();
    }

    /// <summary>Shows FlipModel's change history, for one executable or for all of them.</summary>
    public static async Task ShowHistoryAsync(XamlRoot root, string? exe = null, string? name = null)
    {
        var items = FlipStore.Current.History
            .Where(h => exe is null || string.Equals(h.ExePath, exe, StringComparison.OrdinalIgnoreCase))
            .Reverse()
            .Take(200)
            .ToList();

        var panel = new StackPanel { Spacing = 10 };
        if (items.Count == 0)
            panel.Children.Add(new TextBlock { Text = "No changes recorded yet.", Foreground = ThemeManager.Muted });
        foreach (var h in items)
        {
            var row = new StackPanel { Spacing = 1 };
            var target = exe is null && h.ExePath.Length > 0 ? "  ·  " + Path.GetFileName(h.ExePath) : "";
            row.Children.Add(new TextBlock { Text = h.Action + target, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            row.Children.Add(new TextBlock { Text = h.Detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            row.Children.Add(new TextBlock { Text = h.Time, FontSize = 11, Foreground = ThemeManager.Muted });
            panel.Children.Add(row);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = (root.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default,
            Title = name is null ? "Change history" : "History · " + name,
            Content = new ScrollViewer { Content = panel, MaxHeight = 460, Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close
        };
        await dialog.ShowAsync();
    }

    // ---------------------------------------------------------------- apply + restore + delete

    private List<string> SelectedPaths() => Games.Where(g => g.Selected).Select(g => g.Path).ToList();

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedPaths();
        if (selected.Count == 0 || ModeChoices.SelectedItem is not FlipMode mode) return;

        var dx12Only = Games.Where(g => g.Selected && g.Dx12 == Dx12Support.Only).Select(g => g.Name).ToList();
        var both = Games.Where(g => g.Selected && g.Dx12 == Dx12Support.Both).Select(g => g.Name).ToList();
        if (dx12Only.Count + both.Count > 0)
        {
            static string Names(List<string> names)
                => string.Join(", ", names.Take(6)) + (names.Count > 6 ? $" and {names.Count - 6} more" : "");
            var notes = new List<string>();
            if (dx12Only.Count > 0)
                notes.Add("DirectX 12 detected, no DirectX 11 found: " + Names(dx12Only)
                    + ". DirectX 12 always presents through the flip model and ignores this flip flag, so the mode will most likely not change.");
            if (both.Count > 0)
                notes.Add("Works only when run in DirectX 11: " + Names(both)
                    + ". Choose DirectX 11 in the game's graphics settings or launch options.");
            notes.Add("The compatibility flags still apply.");
            var warn = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = dx12Only.Count > 0 ? "DirectX 12 detected" : "Works only in DirectX 11",
                Content = new TextBlock { Text = string.Join("\n\n", notes), TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = dx12Only.Count > 0 ? "Apply anyway" : "Apply",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await warn.ShowAsync() != ContentDialogResult.Primary) return;
        }
        var flags = mode.Flags ?? 0;
        if (mode.Id == "custom" && !FlipModes.TryParseCustom(CustomHexBox.Text, out flags))
        {
            SetStatus("The custom value must be hexadecimal from 1 to FFFF.", ThemeManager.Danger);
            CustomHexBox.Focus(FocusState.Programmatic);
            return;
        }

        var fso = FsoCheck.IsChecked == true;
        var dpi = DpiCheck.IsChecked == true;
        var allUsers = AllUsersCheck.IsChecked == true;
        var payload = new Dictionary<string, string>
        {
            ["paths"] = JsonSerializer.Serialize(selected),
            ["mode"] = mode.Id,
            ["flags"] = flags.ToString(CultureInfo.InvariantCulture),
            ["fso"] = fso ? "1" : "0",
            ["dpi"] = dpi ? "1" : "0",
            ["allUsers"] = allUsers ? "1" : "0"
        };
        await RunFlipAsync("Applying " + mode.Name + " to " + selected.Count + " game(s)...",
            FlipTasks.ApplyAllUsers,
            allUsers || selected.Any(TouchesAllUsers),
            payload,
            log => FlipEngine.Apply(selected, mode, flags, fso, dpi, log, allUsers));
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedPaths();
        if (selected.Count == 0) return;
        _ = RunFlipAsync("Restoring " + selected.Count + " game(s)...",
            FlipTasks.RevertAllUsers,
            selected.Any(TouchesAllUsers),
            new() { ["paths"] = JsonSerializer.Serialize(selected) },
            log => FlipEngine.Revert(selected, log));
    }

    private async void DeleteAll_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedPaths();
        if (selected.Count == 0) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Delete all values?",
            Content = "This deletes the flip entry and the fullscreen/DPI compatibility flags for "
                + selected.Count + " game(s), whether or not FlipModel saved them. Windows and the game recreate the defaults on the next launch. Restore selected cannot bring these back; the registry backup in the data folder can.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        await RunFlipAsync("Deleting all values for " + selected.Count + " game(s)...",
            FlipTasks.DeleteAllUsers,
            selected.Any(p => TouchesAllUsers(p) || FlipEngine.GetLayerValue(p, true) is not null),
            new() { ["paths"] = JsonSerializer.Serialize(selected) },
            log => FlipEngine.DeleteAll(selected, log));
    }

    private static bool TouchesAllUsers(string path) => FlipStore.Tracked(path)?.TouchedAllUsers == true;

    /// <summary>Runs one flip action in-process, or in the elevated child when it touches HKLM.</summary>
    private async Task RunFlipAsync(string starting, string elevatedTaskId, bool needsAdmin,
        Dictionary<string, string> payload, Func<Action<string>, FlipApplyResult> local)
    {
        _busy = true;
        UpdateSelection();
        SetStatus(starting, ThemeManager.Accent);
        AppLog.Write(starting);
        try
        {
            if (needsAdmin && !Win32.IsAdmin())
            {
                if (!Elevation.IsSupported || TaskCatalog.Get(elevatedTaskId) is not { } def)
                {
                    SetStatus("Start FlipModel from FlipModel.exe to change all-user flags.", ThemeManager.Danger);
                    return;
                }
                string? last = null;
                var ok = await Elevation.RunTaskAsync(def, payload, line => { last = line; Report(line); });
                FlipStore.Load();
                LoadFlags();
                SetStatus(ok
                        ? last ?? "Done."
                        : "Did not complete: " + (last ?? "the administrator prompt was declined") + " See Activity for details.",
                    ok ? ThemeManager.Success : ThemeManager.Warning);
                return;
            }

            var result = await Task.Run(() => local(Report));
            LoadFlags();
            SetStatus(result.Message, result.Failed > 0 ? ThemeManager.Warning : result.Applied > 0 ? ThemeManager.Success : ThemeManager.Muted);
        }
        catch (Exception ex)
        {
            SetStatus("Failed: " + ex.Message, ThemeManager.Danger);
            AppLog.Write("Failed: " + ex.Message);
        }
        finally
        {
            _busy = false;
            if (ChangedOnly.IsChecked == true) RefreshVisible();
            UpdateSelection();
        }
    }
}

public sealed class GameVm : INotifyPropertyChanged
{
    private bool _selected;
    private bool _running;
    private bool _registered = true;
    private Dx12Support _dx12;
    private bool _dx12Now;
    private string _flags = "";
    private ImageSource? _icon;

    public GameVm(GameInfo info)
    {
        Path = info.Path;
        Name = info.Game;
        Source = info.Source;
    }

    public string Path { get; }
    public string Name { get; }
    public string Source { get; }
    public string? IconPath { get; set; }
    public bool Tracked { get; set; }

    public ImageSource? Icon
    {
        get => _icon;
        set { if (!ReferenceEquals(_icon, value)) { _icon = value; OnPropertyChanged(); } }
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public string Flags
    {
        get => _flags;
        set
        {
            if (_flags == value) return;
            _flags = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FlagsVisibility));
        }
    }

    public bool Running
    {
        get => _running;
        set { if (_running != value) { _running = value; OnPropertyChanged(nameof(RunningVisibility)); } }
    }

    /// <summary>False when Windows has no GameConfigStore entry yet; a flag written now may be ignored.</summary>
    public bool Registered
    {
        get => _registered;
        set { if (_registered != value) { _registered = value; OnPropertyChanged(nameof(UnregisteredVisibility)); } }
    }

    /// <summary>Whether the game can render with DirectX 12, which ignores the flip flag.</summary>
    public Dx12Support Dx12
    {
        get => _dx12;
        set
        {
            if (_dx12 == value) return;
            _dx12 = value;
            OnPropertyChanged(nameof(Dx12Visibility));
            OnPropertyChanged(nameof(Dx11And12Visibility));
        }
    }

    /// <summary>The running copy has DirectX 12 loaded. Says nothing about the next run.</summary>
    public bool Dx12Now
    {
        get => _dx12Now;
        set { if (_dx12Now != value) { _dx12Now = value; OnPropertyChanged(nameof(Dx11And12Tip)); } }
    }

    public Visibility Dx12Visibility => _dx12 == Dx12Support.Only ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Dx11And12Visibility => _dx12 == Dx12Support.Both ? Visibility.Visible : Visibility.Collapsed;
    public string Dx11And12Tip => (_dx12Now ? "Running with DirectX 12 right now. " : "")
        + "This game contains both DirectX 11 and DirectX 12. The mode works when it runs in DirectX 11, so choose DirectX 11 in its graphics settings or launch options.";
    public Visibility FlagsVisibility => _flags.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility RunningVisibility => _running ? Visibility.Visible : Visibility.Collapsed;
    public Visibility UnregisteredVisibility => _registered ? Visibility.Collapsed : Visibility.Visible;

    public override string ToString() => Name;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
