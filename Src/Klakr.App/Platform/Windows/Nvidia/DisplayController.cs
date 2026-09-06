using System.Runtime.Versioning;

namespace Klakr.App.Platform.Windows.Nvidia;

/// <summary>
/// Single per-monitor entry point. Combines NVAPI (Digital Vibrance, Hue) and the GDI gamma
/// ramp (Brightness, Contrast, Gamma) so the rest of the app deals only in monitor names.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DisplayController
{
    public static bool TryInitialize() => NvidiaColor.TryInitialize();

    public static void Shutdown() => NvidiaColor.Shutdown();

    /// <summary>Stable ids of the connected monitors, in enumeration order.</summary>
    public static IReadOnlyList<string> MonitorIds
        => NvidiaColor.Monitors.Select(m => m.Id).ToList();

    /// <summary>Stable id paired with the model name to show for it.</summary>
    public static IReadOnlyList<(string Id, string FriendlyName)> MonitorChoices
        => NvidiaColor.Monitors.Select(m => (m.Id, m.FriendlyName)).ToList();

    /// <summary>Current GDI device name for a monitor, or null if it is not connected now.</summary>
    public static string? GdiNameFor(string monitorId)
        => NvidiaColor.Monitors.FirstOrDefault(m => m.Id == monitorId)?.GdiName;

    public static DisplayPreset Default => NvidiaColor.Default;

    /// <summary>
    /// True if the GDI gamma LUT is writable for this monitor, i.e. whether the Brightness /
    /// Contrast / Gamma sliders can do anything at all. Digital Vibrance and Hue go through
    /// NVAPI and are unaffected by this.
    /// </summary>
    public static bool IsGammaSupported(string monitorId)
        => GdiNameFor(monitorId) is string gdi && GammaRamp.IsSupported(gdi);

    /// <summary>
    /// Applies the preset to the named monitor and reports what actually landed. Each of the three
    /// channels is attempted independently so one failure does not suppress the others.
    /// </summary>
    public static DisplayApplyResult ApplyToMonitor(string monitorId, DisplayPreset preset)
    {
        NvidiaMonitor? monitor = NvidiaColor.Monitors.FirstOrDefault(m => m.Id == monitorId);
        if (monitor is null)
            return DisplayApplyResult.UnknownMonitor;

        GammaRamp.GammaResult gamma =
            GammaRamp.Apply(monitor.GdiName, preset.Brightness, preset.Contrast, preset.Gamma);

        string? vibranceError = null;
        try
        {
            NvidiaColor.ApplyDigitalVibrance(monitor, preset.DigitalVibrance);
        }
        catch (Exception ex)
        {
            vibranceError = ex.Message;
        }

        string? hueError = null;
        try
        {
            NvidiaColor.ApplyHue(monitor, preset.Hue);
        }
        catch (Exception ex)
        {
            hueError = ex.Message;
        }

        return new DisplayApplyResult(true, gamma, vibranceError, hueError);
    }
}

/// <summary>What a single <see cref="DisplayController.ApplyToMonitor"/> call managed to change.</summary>
[SupportedOSPlatform("windows")]
internal sealed record DisplayApplyResult(
    bool MonitorKnown,
    GammaRamp.GammaResult Gamma,
    string? VibranceError,
    string? HueError)
{
    public static readonly DisplayApplyResult UnknownMonitor =
        new(false, GammaRamp.GammaResult.CreateDcFailed, null, null);

    /// <summary>True when every channel applied cleanly - the only case worth no comment in the log.</summary>
    public bool FullyApplied
        => MonitorKnown && Gamma == GammaRamp.GammaResult.Applied
           && VibranceError is null && HueError is null;

    /// <summary>Human-readable reason the apply was partial, or null when it was not.</summary>
    public string? FailureSummary()
    {
        if (FullyApplied)
            return null;
        if (!MonitorKnown)
            return "monitor is not currently connected";

        List<string> parts = [];
        switch (Gamma)
        {
            case GammaRamp.GammaResult.CreateDcFailed:
                parts.Add("B/C/G: could not open a device context");
                break;
            case GammaRamp.GammaResult.SetRejected:
                parts.Add("B/C/G: SetDeviceGammaRamp rejected the ramp");
                break;
        }
        if (VibranceError is not null)
            parts.Add($"DV: {VibranceError}");
        if (HueError is not null)
            parts.Add($"Hue: {HueError}");

        return string.Join("; ", parts);
    }
}
