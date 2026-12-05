using FlipModel.Core;

namespace FlipModel.Tweaks;

public static class SystemTweaks
{
    private const string Dwm = @"SOFTWARE\Microsoft\Windows\DWM";
    private const string GameConfig = @"System\GameConfigStore";
    private const string FseGroup = "fse";

    public static void Register()
    {
        TaskCatalog.Register("mpo_off", "Disable Multiplane Overlay (MPO)", true, ctx => RunMpo(ctx, false));
        TaskCatalog.Register("mpo_on", "Enable Multiplane Overlay (MPO)", true, ctx => RunMpo(ctx, true));
        TaskCatalog.Register("fse_optimal", "Set the optimal fullscreen exclusive flags", false, RunFseOptimal);
        TaskCatalog.Register("fse_restore", "Restore the previous fullscreen exclusive flags", false, RunFseRestore);
    }

    public static bool? MpoEnabled()
    {
        try
        {
            var state = RegistryUtil.Read("HKLM", Dwm, "OverlayTestMode");
            if (!state.Exists) return true;
            return !(state.Kind == "DWord" && state.Data == "5");
        }
        catch { return null; }
    }

    private static List<RegValue> FseValues() => new()
    {
        new RegValue("HKCU", GameConfig, "GameDVR_DSEBehavior", RegKind.DWord, 2, "GameDVR_DSEBehavior = 2"),
        new RegValue("HKCU", GameConfig, "GameDVR_DXGIHonorFSEWindowsCompatible", RegKind.DWord, 0, "GameDVR_DXGIHonorFSEWindowsCompatible = 0"),
        new RegValue("HKCU", GameConfig, "GameDVR_FSEBehavior", RegKind.DWord, 2, "GameDVR_FSEBehavior = 2"),
        new RegValue("HKCU", GameConfig, "GameDVR_FSEBehaviorMode", RegKind.DWord, 1, "GameDVR_FSEBehaviorMode = 1"),
        new RegValue("HKCU", GameConfig, "GameDVR_HonorUserFSEBehaviorMode", RegKind.DWord, 1, "GameDVR_HonorUserFSEBehaviorMode = 1")
    };

    public static bool FseApplied() => TweakEngine.IsApplied(FseValues());
    public static bool FseHasSnapshot() => TweakEngine.HasSnapshot(FseGroup);

    private static Task RunFseOptimal(TaskContext ctx)
    {
        var values = FseValues();
        ctx.Step("Saving the previous GameDVR values and writing the optimal fullscreen exclusive flags.");
        foreach (var result in TweakEngine.Apply(FseGroup, values, values, "Fullscreen exclusive (FSE)", ctx.Log))
            ctx.Add(result);
        ctx.Warn("Close and relaunch the game. Most titles read these flags only at startup.");
        return Task.CompletedTask;
    }

    private static Task RunFseRestore(TaskContext ctx)
    {
        if (!TweakEngine.HasSnapshot(FseGroup))
        {
            ctx.Warn("Nothing to restore: FlipModel has not set these flags yet.");
            return Task.CompletedTask;
        }
        ctx.Step("Restoring the previous GameDVR values.");
        foreach (var result in TweakEngine.Restore(FseGroup, null, "Fullscreen exclusive (FSE)", ctx.Log))
            ctx.Add(result);
        ctx.Log("Close and relaunch the game for the previous behavior.");
        return Task.CompletedTask;
    }

    private static Task RunMpo(TaskContext ctx, bool enable)
    {
        var value = new RegValue("HKLM", Dwm, "OverlayTestMode",
            enable ? RegKind.Delete : RegKind.DWord,
            enable ? null : 5,
            enable ? "OverlayTestMode removed" : "OverlayTestMode = 5");
        ctx.Step(enable
            ? "Removing the MPO override so Windows uses multiplane overlays."
            : "Writing the MPO override to disable multiplane overlays.");
        try
        {
            RegistryUtil.Write(value);
            var state = RegistryUtil.Read(value);
            var ok = RegistryUtil.Matches(state, value);
            ctx.Add(new TweakResult("Multiplane overlay (MPO)", enable ? "MPO enabled" : "MPO disabled",
                enable ? "OverlayTestMode removed" : "OverlayTestMode = 5", ok));
        }
        catch (Exception ex)
        {
            ctx.Add(new TweakResult("Multiplane overlay (MPO)", enable ? "MPO enabled" : "MPO disabled", ex.Message, false));
        }
        ctx.Warn("Restart Windows for the change to take effect in games.");
        return Task.CompletedTask;
    }
}
