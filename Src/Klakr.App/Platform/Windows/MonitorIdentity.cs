using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Klakr.App.Platform.Windows;

/// <summary>
/// Resolves a display's GDI device name (<c>\\.\DISPLAY16</c>) to a friendly model name and a
/// stable identity, via <c>QueryDisplayConfig</c>.
/// </summary>
/// <remarks>
/// GDI device names are positional and renumber on driver reinstalls and monitor changes - a
/// machine can sit at <c>\\.\DISPLAY14..16</c> after a few driver swaps. Keying saved presets on
/// that name orphans every preset whenever it shifts, so <see cref="MonitorInfo.StableId"/> is
/// built from the EDID hardware id plus the display target UID instead (for example
/// <c>GBT2716#UID4353</c>), both of which come from the monitor and its connector rather than
/// from enumeration order. Two identical panels stay distinguishable because their UIDs differ.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class MonitorIdentity
{
    /// <summary>One connected display: how GDI names it, how we key it, and what to show a user.</summary>
    internal sealed record MonitorInfo(string GdiName, string StableId, string FriendlyName);

    /// <summary>
    /// Enumerates active displays. Returns an empty list rather than throwing if the display
    /// config cannot be read - callers fall back to raw GDI names.
    /// </summary>
    public static IReadOnlyList<MonitorInfo> Enumerate()
    {
        try
        {
            return EnumerateCore();
        }
        catch
        {
            return [];
        }
    }

    private static List<MonitorInfo> EnumerateCore()
    {
        List<MonitorInfo> result = [];

        if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out uint pathCount, out uint modeCount) != 0)
            return result;

        PathInfo[] paths = new PathInfo[pathCount];
        ModeInfo[] modes = new ModeInfo[modeCount];
        if (QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, 0) != 0)
            return result;

        for (int i = 0; i < pathCount; i++)
        {
            SourceName source = default;
            source.Header.Type = DeviceInfoGetSourceName;
            source.Header.Size = (uint)Marshal.SizeOf<SourceName>();
            source.Header.AdapterId = paths[i].SourceInfo.AdapterId;
            source.Header.Id = paths[i].SourceInfo.Id;
            if (DisplayConfigGetSourceName(ref source) != 0 || string.IsNullOrEmpty(source.ViewGdiDeviceName))
                continue;

            TargetName target = default;
            target.Header.Type = DeviceInfoGetTargetName;
            target.Header.Size = (uint)Marshal.SizeOf<TargetName>();
            target.Header.AdapterId = paths[i].TargetInfo.AdapterId;
            target.Header.Id = paths[i].TargetInfo.Id;

            string friendly = source.ViewGdiDeviceName;
            string stable = source.ViewGdiDeviceName;

            if (DisplayConfigGetTargetName(ref target) == 0)
            {
                if (!string.IsNullOrWhiteSpace(target.MonitorFriendlyDeviceName))
                    friendly = target.MonitorFriendlyDeviceName.Trim();
                stable = BuildStableId(target.MonitorDevicePath, target.ConnectorInstance)
                         ?? source.ViewGdiDeviceName;
            }

            result.Add(new MonitorInfo(source.ViewGdiDeviceName, stable, friendly));
        }

        return result;
    }

    /// <summary>
    /// Extracts a stable key from a monitor device path, yielding something like
    /// <c>GBT2716#UID4353</c>. The middle path segment starts with the PnP parent instance,
    /// which does change across driver reinstalls, so only the hardware id and the UID are kept.
    /// </summary>
    internal static string? BuildStableId(string? devicePath, uint connectorInstance)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
            return null;

        string[] parts = devicePath.Split('#');
        if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[1]))
            return null;

        string hardwareId = parts[1];
        int uidAt = parts[2].IndexOf("UID", StringComparison.OrdinalIgnoreCase);
        if (uidAt >= 0)
            return hardwareId + "#" + parts[2][uidAt..];

        // No UID in the path: the connector index still separates identical panels, and is
        // stable for as long as each monitor stays on its current port.
        return hardwareId + "#C" + connectorInstance;
    }

    /// <summary>True if a key came from the old scheme, where presets were keyed by GDI name.</summary>
    public static bool IsLegacyGdiKey(string key)
        => key.StartsWith(@"\\.\", StringComparison.Ordinal);

    private const uint QdcOnlyActivePaths = 2;
    private const uint DeviceInfoGetSourceName = 1;
    private const uint DeviceInfoGetTargetName = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rational { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathSourceInfo { public Luid AdapterId; public uint Id; public uint ModeInfoIdx; public uint StatusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTargetInfo
    {
        public Luid AdapterId; public uint Id; public uint ModeInfoIdx;
        public uint OutputTechnology; public uint Rotation; public uint Scaling;
        public Rational RefreshRate; public uint ScanLineOrdering;
        public int TargetAvailable; public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo { public PathSourceInfo SourceInfo; public PathTargetInfo TargetInfo; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ModeInfo { public uint InfoType; public uint Id; public Luid AdapterId; public ulong U0, U1, U2, U3, U4, U5; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader { public uint Type; public uint Size; public Luid AdapterId; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string ViewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string MonitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string MonitorDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes, nint currentTopologyId);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int DisplayConfigGetSourceName(ref SourceName info);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int DisplayConfigGetTargetName(ref TargetName info);
}
