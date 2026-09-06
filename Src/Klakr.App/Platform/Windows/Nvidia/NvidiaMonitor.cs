using System.Runtime.Versioning;
using NvAPIWrapper.Display;

namespace Klakr.App.Platform.Windows.Nvidia;

/// <summary>
/// One NVIDIA-attached monitor.
/// </summary>
/// <remarks>
/// Three names, deliberately: <see cref="GdiName"/> is the positional Windows device name
/// (<c>\\.\DISPLAY16</c>) used for gamma-ramp calls; <see cref="Id"/> is the stable key that
/// saved presets hang off, so they survive the renumbering a driver reinstall causes; and
/// <see cref="FriendlyName"/> is the model name shown to the user. See
/// <see cref="MonitorIdentity"/> for why the GDI name cannot be trusted as an identity.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class NvidiaMonitor
{
    public NvidiaMonitor(Display display, MonitorIdentity.MonitorInfo? identity)
    {
        Display = display;
        GdiName = display.Name;
        Id = identity?.StableId ?? display.Name;
        FriendlyName = identity?.FriendlyName ?? display.Name;
    }

    /// <summary>Stable identity - the key for persisted presets and for every public API here.</summary>
    public string Id { get; }

    /// <summary>Model name for display in the UI, e.g. "G34WQC".</summary>
    public string FriendlyName { get; }

    /// <summary>Windows GDI device name; valid only for the current session's enumeration.</summary>
    public string GdiName { get; }

    public Display Display { get; }
}
