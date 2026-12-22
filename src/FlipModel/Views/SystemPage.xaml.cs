using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FlipModel.Tweaks;

namespace FlipModel.Views;

public sealed partial class SystemPage : UserControl
{
    private bool _mpoUpdating;

    public event EventHandler<TaskRequestEventArgs>? TaskRequested;

    public SystemPage()
    {
        InitializeComponent();
        Refresh();
    }

    public void Refresh()
    {
        RefreshMpoState();
        RefreshFseState();
    }

    // ---------------------------------------------------------------- MPO

    private void RefreshMpoState()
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
        MpoStatusText.Text = enable ? "On · waiting for approval..." : "Off · waiting for approval...";
        TaskRequested?.Invoke(this, new TaskRequestEventArgs(enable ? "mpo_on" : "mpo_off"));
    }

    // ---------------------------------------------------------------- FSE

    private void RefreshFseState()
    {
        var applied = SystemTweaks.FseApplied();
        var saved = SystemTweaks.FseHasSnapshot();
        FseRestoreButton.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        FseStatusText.Text = applied ? "Set · relaunch game" : saved ? "Changed" : "Not set";
        FseStatusText.Foreground = applied ? ThemeManager.Success : ThemeManager.Muted;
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
}
