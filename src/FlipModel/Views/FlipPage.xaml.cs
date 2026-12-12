using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using FlipModel.Core;
using FlipModel.Flip;
using FlipModel.Tweaks;

namespace FlipModel.Views;

public sealed partial class FlipPage : UserControl
{
    private readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);
    private bool _scanning;
    private bool _busy;
    private bool _loaded;
    private bool _mpoUpdating;

    public List<FlipMode> Modes { get; } = FlipModes.All;
    public event EventHandler<TaskRequestEventArgs>? TaskRequested;
    public ObservableCollection<GameVm> Games { get; } = new();
    public ObservableCollection<GameVm> VisibleGames { get; } = new();

    public FlipPage()
    {
        InitializeComponent();
        DataContext = this;
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            RefreshSystemState();
            SelectInitialMode();
            await ScanAsync();
        };
    }

    private void SelectInitialMode()
    {
        var index = Modes.FindIndex(m => m.Id == "indep");
        if (index < 0) index = 0;
        ModeChoices.SelectedIndex = index;
        UpdateModeDetails(Modes[index]);
    }

    private void SetStatus(string text, Brush brush)
    {
        StatusText.Text = text;
        StatusDot.Fill = brush;
        ToolTipService.SetToolTip(StatusText, text);
    }

    private void UpdateModeDetails(FlipMode? mode = null)
    {
        mode ??= ModeChoices.SelectedItem as FlipMode
                 ?? (ModeChoices.SelectedIndex >= 0 && ModeChoices.SelectedIndex < Modes.Count ? Modes[ModeChoices.SelectedIndex] : null);
        if (mode is null) return;
        DetailName.Text = mode.Name;
        DetailHex.Text = string.IsNullOrEmpty(mode.Hex) ? "hex" : mode.Hex;
        DetailAbout.Text = mode.About;
        RiskText.Text = mode.Risky ? "Unverified. " + mode.Note + "." : "";
        RiskNote.Visibility = mode.Risky ? Visibility.Visible : Visibility.Collapsed;
        CustomHexBox.Visibility = mode.Id == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateModeDetails();
    }

    // ---------------------------------------------------------------- MPO

    public void RefreshMpoState()
    {
        var enabled = SystemTweaks.MpoEnabled();
        _mpoUpdating = true;
        try
        {
            MpoToggle.IsEnabled = enabled is not null;
            MpoToggle.IsOn = enabled != false;
            MpoStatusText.Text = enabled switch
            {
                true => "On · Hardware Composed",
                false => "Off · Hardware",
                null => "Could not read the registry value."
            };
        }
        finally
        {
            _mpoUpdating = false;
        }
    }

    private void Mpo_Toggled(object sender, RoutedEventArgs e)
    {
        if (_mpoUpdating) return;
        var enable = MpoToggle.IsOn;
        MpoStatusText.Text = enable
            ? "On · waiting for approval..."
            : "Off · waiting for approval...";
        TaskRequested?.Invoke(this, new TaskRequestEventArgs(enable ? "mpo_on" : "mpo_off"));
    }

    // ---------------------------------------------------------------- FSE

    public void RefreshFseState()
    {
        var applied = SystemTweaks.FseApplied();
        var saved = SystemTweaks.FseHasSnapshot();
        FseRestoreButton.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        if (applied)
        {
            FseStatusText.Text = "Set · relaunch game";
            FseStatusText.Foreground = ThemeManager.Success;
        }
        else
        {
            FseStatusText.Text = saved ? "Changed" : "Not set.";
            FseStatusText.Foreground = ThemeManager.Muted;
        }
    }

    public void RefreshSystemState()
    {
        RefreshMpoState();
        RefreshFseState();
    }

    private void SetFse_Click(object sender, RoutedEventArgs e)
    {
        FseStatusText.Text = "Writing the GameDVR flags...";
        FseStatusText.Foreground = ThemeManager.Accent;
        TaskRequested?.Invoke(this, new TaskRequestEventArgs("fse_optimal"));
    }

    private void RestoreFse_Click(object sender, RoutedEventArgs e)
    {
        FseStatusText.Text = "Restoring the previous flags...";
        FseStatusText.Foreground = ThemeManager.Accent;
        TaskRequested?.Invoke(this, new TaskRequestEventArgs("fse_restore"));
    }

    // ---------------------------------------------------------------- scan

    private async Task ScanAsync()
    {
        if (_scanning) return;
        _scanning = true;
        UpdateSelection();
        SetStatus("Scanning installed games...", ThemeManager.Muted);

        var keep = Games.Where(g => g.Selected).Select(g => g.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = _added.Where(File.Exists).ToList();

        try
        {
            var vms = await Task.Run(() => BuildGames(added));
            Games.Clear();
            VisibleGames.Clear();
            foreach (var vm in vms)
            {
                vm.Selected = keep.Contains(vm.Path);
                vm.PropertyChanged += Game_PropertyChanged;
                Games.Add(vm);
            }

            LoadFlags();
            RefreshVisible();
            UpdateSelection();
            SetStatus(Games.Count == 0
                ? "No installed games were found. Add an executable by hand."
                : Games.Count + " game(s) found. Select the ones to change, then Apply.",
                Games.Count == 0 ? ThemeManager.Warning : ThemeManager.Muted);

            await Task.WhenAll(Games.Select(async game =>
            {
                var image = await IconCache.LoadAsync(game.IconPath);
                if (image is not null) game.Icon = image;
            }));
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

    private static List<GameVm> BuildGames(List<string> added)
    {
        var merged = new Dictionary<string, GameInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in GameScanner.GetInstalledGames()) merged.TryAdd(game.Path, game);
        foreach (var path in added)
        {
            if (!File.Exists(path) || merged.ContainsKey(path)) continue;
            merged[path] = new GameInfo(Path.GetFileNameWithoutExtension(path), "Added", path);
        }
        foreach (var entry in FlipStore.Current.Entries)
        {
            if (!File.Exists(entry.ExePath) || merged.ContainsKey(entry.ExePath)) continue;
            merged[entry.ExePath] = new GameInfo(Path.GetFileNameWithoutExtension(entry.ExePath), "Tracked", entry.ExePath);
        }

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
        foreach (var game in Games)
        {
            var parts = new List<string>();
            if (flags.TryGetValue(game.Path, out var entry) && entry.Flags is int value)
                parts.Add("0x" + value.ToString("X"));

            var user = userLayers.TryGetValue(game.Path, out var u) ? u : null;
            var all = allLayers.TryGetValue(game.Path, out var a) ? a : null;
            var allTokens = FlipEngine.SplitTokens(all);
            var tokens = FlipEngine.SplitTokens(user).Concat(allTokens).ToList();
            if (tokens.Contains(FlipEngine.TokenFso, StringComparer.OrdinalIgnoreCase)) parts.Add("FSO");
            if (tokens.Contains(FlipEngine.TokenDpi, StringComparer.OrdinalIgnoreCase)) parts.Add("DPI");
            if (allTokens.Contains(FlipEngine.TokenFso, StringComparer.OrdinalIgnoreCase)
                || allTokens.Contains(FlipEngine.TokenDpi, StringComparer.OrdinalIgnoreCase)) parts.Add("All users");

            if (FlipStore.Tracked(game.Path) is not null) parts.Add("Tracked");
            game.Flags = string.Join("  ·  ", parts);
        }
        UpdateTracked();
    }

    private void UpdateTracked()
    {
        var count = Games.Count(g => FlipStore.Tracked(g.Path) is not null);
        TrackedText.Text = count + " managed";
        TrackedPill.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- filtering + selection

    private void RefreshVisible()
    {
        var query = (SearchBox.Text ?? "").Trim();
        VisibleGames.Clear();
        foreach (var game in Games)
        {
            if (query.Length == 0
                || game.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || game.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                || game.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                VisibleGames.Add(game);
            }
        }

        GameCountText.Text = query.Length == 0
            ? Games.Count + " found"
            : VisibleGames.Count + " of " + Games.Count;
        EmptyState.Visibility = VisibleGames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        RefreshVisible();
    }

    private void UpdateSelection()
    {
        var selected = Games.Count(g => g.Selected);
        SelectionText.Text = selected == 0
            ? "No games selected"
            : selected + (selected == 1 ? " game selected" : " games selected");
        ApplyButton.Content = selected > 0 ? "Apply to " + selected : "Apply";

        ApplyButton.IsEnabled = selected > 0 && !_busy && !_scanning;
        RestoreButton.IsEnabled = selected > 0 && !_busy && !_scanning;
        DeleteAllButton.IsEnabled = selected > 0 && !_busy && !_scanning;
        SelectAllButton.IsEnabled = VisibleGames.Count > 0 && !_busy && !_scanning;
        ClearButton.IsEnabled = selected > 0 && !_busy && !_scanning;
        RefreshButton.IsEnabled = !_busy && !_scanning;
        AddButton.IsEnabled = !_busy && !_scanning;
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
            if (string.IsNullOrWhiteSpace(path) || Games.Any(g => g.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            _added.Add(path);
            var iconPath = await Task.Run(() => IconCache.PathFor(path));
            var vm = new GameVm(new GameInfo(Path.GetFileNameWithoutExtension(path), "Added", path))
            {
                Selected = true,
                IconPath = iconPath
            };
            vm.PropertyChanged += Game_PropertyChanged;
            Games.Add(vm);
            vm.Icon = await IconCache.LoadAsync(iconPath);
            added++;
        }

        if (added > 0)
        {
            LoadFlags();
            RefreshVisible();
            UpdateSelection();
            SetStatus(added + " executable(s) added.", ThemeManager.Muted);
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var game in VisibleGames) game.Selected = true;
        UpdateSelection();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var game in Games) game.Selected = false;
        UpdateSelection();
    }

    // ---------------------------------------------------------------- apply + restore

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var selected = Games.Where(g => g.Selected).Select(g => g.Path).ToList();
        if (selected.Count == 0 || ModeChoices.SelectedItem is not FlipMode mode) return;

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
        var elevate = allUsers || selected.Any(p => FlipStore.Tracked(p)?.TouchedAllUsers == true);

        _busy = true;
        UpdateSelection();
        SetStatus("Applying " + mode.Name + " to " + selected.Count + " game(s)...", ThemeManager.Accent);
        try
        {
            if (elevate && !Win32.IsAdmin())
            {
                if (!Elevation.IsSupported)
                {
                    SetStatus("Start FlipModel from FlipModel.exe to change all-user flags.", ThemeManager.Danger);
                    return;
                }

                var def = TaskCatalog.Get(FlipTasks.ApplyAllUsers);
                if (def is null)
                {
                    SetStatus("The all-user apply task is not available.", ThemeManager.Danger);
                    return;
                }

                var payload = new Dictionary<string, string>
                {
                    ["paths"] = JsonSerializer.Serialize(selected),
                    ["mode"] = mode.Id,
                    ["flags"] = flags.ToString(CultureInfo.InvariantCulture),
                    ["fso"] = fso ? "1" : "0",
                    ["dpi"] = dpi ? "1" : "0",
                    ["allUsers"] = allUsers ? "1" : "0"
                };
                var ok = await Elevation.RunTaskAsync(def, payload,
                    line => SetStatus(line, ThemeManager.Muted));
                FlipStore.Load();
                LoadFlags();
                SetStatus(ok
                        ? "Applied " + mode.Name + " and the all-user compatibility flags. Restart the game."
                        : "The all-user apply did not complete. Check the activity pane for details.",
                    ok ? ThemeManager.Success : ThemeManager.Warning);
                return;
            }

            var result = await Task.Run(() => FlipEngine.ApplyAsync(selected, mode, flags, fso, dpi,
                line => DispatcherQueue.TryEnqueue(() => SetStatus(line, ThemeManager.Muted)), allUsers));
            FlipStore.Save();
            LoadFlags();
            SetStatus(result.Message, result.Failed > 0 ? ThemeManager.Warning : ThemeManager.Success);
        }
        catch (Exception ex)
        {
            SetStatus("Apply failed: " + ex.Message, ThemeManager.Danger);
        }
        finally
        {
            _busy = false;
            UpdateSelection();
        }
    }

    private async void DeleteAll_Click(object sender, RoutedEventArgs e)
    {
        var selected = Games.Where(g => g.Selected).Select(g => g.Path).ToList();
        if (selected.Count == 0) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete all values?",
            Content = "This deletes the flip entry and the fullscreen/DPI compatibility flags for "
                + selected.Count + " game(s), whether or not FlipModel saved them. Windows and the game recreate the defaults on the next launch. Restore selected cannot bring these back.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var needsAdmin = selected.Any(p =>
            FlipStore.Tracked(p)?.TouchedAllUsers == true ||
            FlipEngine.GetLayerValue(p, true) is not null);

        _busy = true;
        UpdateSelection();
        SetStatus("Deleting all values for " + selected.Count + " game(s)...", ThemeManager.Accent);
        try
        {
            if (needsAdmin && !Win32.IsAdmin())
            {
                if (!Elevation.IsSupported)
                {
                    SetStatus("Start FlipModel from FlipModel.exe to delete all-user flags.", ThemeManager.Danger);
                    return;
                }

                var def = TaskCatalog.Get(FlipTasks.DeleteAllUsers);
                if (def is null)
                {
                    SetStatus("The delete task is not available.", ThemeManager.Danger);
                    return;
                }

                var payload = new Dictionary<string, string> { ["paths"] = JsonSerializer.Serialize(selected) };
                var ok = await Elevation.RunTaskAsync(def, payload,
                    line => SetStatus(line, ThemeManager.Muted));
                FlipStore.Load();
                LoadFlags();
                SetStatus(ok
                        ? "Deleted the values. Windows recreates the defaults when a game starts."
                        : "The delete did not complete. Check the activity pane for details.",
                    ok ? ThemeManager.Success : ThemeManager.Warning);
                return;
            }

            var result = await Task.Run(() => FlipEngine.DeleteAll(selected,
                line => DispatcherQueue.TryEnqueue(() => SetStatus(line, ThemeManager.Muted))));
            FlipStore.Save();
            LoadFlags();
            SetStatus(result.Message, result.Failed > 0 ? ThemeManager.Warning : ThemeManager.Success);
        }
        catch (Exception ex)
        {
            SetStatus("Delete failed: " + ex.Message, ThemeManager.Danger);
        }
        finally
        {
            _busy = false;
            UpdateSelection();
        }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var selected = Games.Where(g => g.Selected).Select(g => g.Path).ToList();
        if (selected.Count == 0) return;

        var elevate = selected.Any(p => FlipStore.Tracked(p)?.TouchedAllUsers == true);

        _busy = true;
        UpdateSelection();
        SetStatus("Restoring " + selected.Count + " game(s)...", ThemeManager.Accent);
        try
        {
            if (elevate && !Win32.IsAdmin())
            {
                if (!Elevation.IsSupported)
                {
                    SetStatus("Start FlipModel from FlipModel.exe to restore all-user flags.", ThemeManager.Danger);
                    return;
                }

                var def = TaskCatalog.Get(FlipTasks.RevertAllUsers);
                if (def is null)
                {
                    SetStatus("The all-user restore task is not available.", ThemeManager.Danger);
                    return;
                }

                var payload = new Dictionary<string, string> { ["paths"] = JsonSerializer.Serialize(selected) };
                var ok = await Elevation.RunTaskAsync(def, payload,
                    line => SetStatus(line, ThemeManager.Muted));
                FlipStore.Load();
                LoadFlags();
                SetStatus(ok
                        ? "Restored. Restart the games for it to take effect."
                        : "The all-user restore did not complete. Check the activity pane for details.",
                    ok ? ThemeManager.Success : ThemeManager.Warning);
                return;
            }

            var result = await Task.Run(() => FlipEngine.Revert(selected,
                line => DispatcherQueue.TryEnqueue(() => SetStatus(line, ThemeManager.Muted))));
            FlipStore.Save();
            LoadFlags();
            SetStatus(result.Message, result.Failed > 0 ? ThemeManager.Warning : ThemeManager.Success);
        }
        catch (Exception ex)
        {
            SetStatus("Restore failed: " + ex.Message, ThemeManager.Danger);
        }
        finally
        {
            _busy = false;
            UpdateSelection();
        }
    }
}

public sealed class GameVm : INotifyPropertyChanged
{
    private bool _selected;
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

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value)) return;
            _icon = value;
            OnPropertyChanged();
        }
    }

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            OnPropertyChanged();
        }
    }

    public override string ToString() => Name;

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

    public Visibility FlagsVisibility => string.IsNullOrEmpty(_flags) ? Visibility.Collapsed : Visibility.Visible;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
