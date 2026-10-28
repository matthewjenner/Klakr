using System.Runtime.Versioning;
using Klakr.App.Input;
using Klakr.App.Platform.Windows;
using Klakr.App.Platform.Windows.Nvidia;
using Klakr.Core;
using Klakr.Core.Engine;
using Klakr.Core.Input;
using Klakr.Core.Persistence;
using Klakr.Core.Steps;

namespace Klakr.App.Services;

/// <summary>
/// Composition root. Owns the input hook, the key-state tracker and the engine.
/// </summary>
/// <remarks>
/// Every <em>enabled</em> profile is "armed" - its hotkey is listened for. Pressing an armed
/// profile's hotkey runs that profile; pressing it again stops; pressing a different armed
/// profile's hotkey switches. Only one sequence runs at a time (one engine).
/// </remarks>
public sealed class AppHost : IDisposable
{
    private readonly SharpHookAdapter _input;
    private readonly KeyState _keyState = new();
    private readonly Lock _gate = new();
    private readonly SettingsStore _settingsStore;
    private readonly UpdateService _updates;
    private readonly KeepAwakeService _keepAwake;

    private List<Profile> _armed = [];
    private Profile? _running;
    private DateTime? _engineStartedUtc;

    // Keys the Send-Key tool has pressed but not released. Cleared on Dispose so a held
    // key doesn't outlive the app - otherwise Windows would keep "seeing" it pressed.
    private readonly HashSet<Key> _heldByTestTool = [];

    // Written on the UI thread (CaptureNextHotkeyAsync), read on the hook thread (OnKeyPressed).
    private volatile TaskCompletionSource<Hotkey>? _hotkeyCapture;

    /// <summary>Fixed panic key - stops any running sequence, independent of profile hotkeys.</summary>
    public static readonly Key PanicStopKey = Key.Pause;

    public AppHost()
    {
        _input = new SharpHookAdapter();
        Engine = new SequenceEngine(_input, _keyState);
        Store = new ProfileStore(ProfilePaths.ProfileDirectory);

        _settingsStore = new SettingsStore(ProfilePaths.SettingsFilePath);
        // First: non-destructive schema migration. Reads existing values, fills in defaults
        // for any newly-added properties, writes back. Old (unknown) keys are dropped; every
        // value the user has set is preserved.
        bool migrated = _settingsStore.MigrateSchemaIfNeeded();
        Settings = _settingsStore.Load();
        if (migrated)
            DiagLog.SettingsMigrated();

        if (OperatingSystem.IsWindows() && DisplayController.TryInitialize())
        {
            IsNvidiaAvailable = true;
            MonitorIds = DisplayController.MonitorIds;
            MonitorChoices = BuildMonitorChoices();
            MigrateDisplayPresetKeys();
            ProbeGammaSupport();
            if (Settings.DisplayPresetActive)
                ApplyAllDisplayPresets();
        }
        else
        {
            MonitorIds = [];
            MonitorChoices = [];
        }

        EnsureAtLeastOneProfile();
        ReloadArmedProfiles();

        _input.KeyPressed += OnKeyPressed;
        _input.KeyReleased += OnKeyReleased;

        // Built last so it can read Settings.SkippedUpdateVersion and call back into UpdateSettings.
        _updates = new UpdateService(this);

        // Keep Awake reads Settings and calls PressKey/ReleaseKey and SetThreadExecutionState
        // via the platform helpers; built last for the same reason.
        _keepAwake = new KeepAwakeService(this);

        // Watch engine transitions so DiagLog can report start/stop with elapsed time.
        Engine.State.Changed += (_, runState) =>
        {
            if (runState == RunState.Running)
            {
                _engineStartedUtc = DateTime.UtcNow;
                string name;
                lock (_gate)
                    name = _running?.Name ?? "(ad-hoc)";
                DiagLog.EngineStarted(name);
            }
            else if (_engineStartedUtc is DateTime start)
            {
                DiagLog.EngineStopped(DateTime.UtcNow - start);
                _engineStartedUtc = null;
            }
        };
    }

    public SequenceEngine Engine { get; }

    public ProfileStore Store { get; }

    /// <summary>App-wide settings (overlay placement, ...). Update via <see cref="UpdateSettings"/>.</summary>
    public AppSettings Settings { get; private set; }

    /// <summary>Raised after <see cref="Settings"/> changes - fired on the caller's thread.</summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>True when NVAPI is loaded and the Display tab should be available.</summary>
    public bool IsNvidiaAvailable { get; }

    /// <summary>Stable ids of NVIDIA-attached monitors (empty when NVAPI is unavailable).</summary>
    public IReadOnlyList<string> MonitorIds { get; }

    /// <summary>Monitors for the Display tab dropdown - stable id plus the label to show.</summary>
    public IReadOnlyList<MonitorChoice> MonitorChoices { get; }

    /// <summary>
    /// Builds the dropdown entries, disambiguating identical models. Two G27QC panels would
    /// otherwise render as two indistinguishable rows, so repeats get a trailing index.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static List<MonitorChoice> BuildMonitorChoices()
    {
        IReadOnlyList<(string Id, string FriendlyName)> raw = DisplayController.MonitorChoices;
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach ((_, string friendly) in raw)
            seen[friendly] = seen.GetValueOrDefault(friendly) + 1;

        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        List<MonitorChoice> choices = [];
        foreach ((string id, string friendly) in raw)
        {
            string label = friendly;
            if (seen[friendly] > 1)
            {
                int n = used.GetValueOrDefault(friendly) + 1;
                used[friendly] = n;
                label = $"{friendly} ({n})";
            }
            choices.Add(new MonitorChoice(id, label));
        }
        return choices;
    }

    /// <summary>
    /// Moves presets saved under the old GDI-name keys onto stable ids, and drops the ones that
    /// no longer match anything.
    /// </summary>
    /// <remarks>
    /// GDI names renumber whenever the display driver or monitor set changes, so the old scheme
    /// both orphaned live monitors' presets and accumulated dead entries the user had to clean
    /// out of settings.json by hand. Legacy keys that map to a connected monitor are rewritten;
    /// legacy keys that map to nothing are unrecoverable and are removed. Stable-id keys are
    /// always kept, even when that monitor is currently unplugged - that is the whole point.
    /// </remarks>
    [SupportedOSPlatform("windows")]
    private void MigrateDisplayPresetKeys()
    {
        if (Settings.DisplayPresets.Count == 0 && Settings.LastDisplayName is null)
            return;

        var byGdiName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (MonitorIdentity.MonitorInfo info in MonitorIdentity.Enumerate())
            byGdiName[info.GdiName] = info.StableId;

        var migrated = new Dictionary<string, DisplayPreset>(StringComparer.Ordinal);
        int rewritten = 0;
        int dropped = 0;

        foreach ((string key, DisplayPreset preset) in Settings.DisplayPresets)
        {
            if (!MonitorIdentity.IsLegacyGdiKey(key))
            {
                migrated[key] = preset;
                continue;
            }

            if (byGdiName.TryGetValue(key, out string? stableId))
            {
                // Never let a legacy key clobber a preset already saved under the stable id.
                if (migrated.TryAdd(stableId, preset))
                    rewritten++;
            }
            else
            {
                dropped++;
            }
        }

        string? lastDisplay = Settings.LastDisplayName;
        if (lastDisplay is not null && MonitorIdentity.IsLegacyGdiKey(lastDisplay))
            lastDisplay = byGdiName.GetValueOrDefault(lastDisplay);

        if (rewritten == 0 && dropped == 0 && lastDisplay == Settings.LastDisplayName)
            return;

        UpdateSettings(Settings with { DisplayPresets = migrated, LastDisplayName = lastDisplay });
        DiagLog.DisplayPresetKeysMigrated(rewritten, dropped);
    }

    /// <summary>Tracks the latest GitHub release and backs the config window's update banner.</summary>
    public UpdateService Updates => _updates;

    /// <summary>Prevents system sleep / fools activity apps. See the Keep Awake tab.</summary>
    public KeepAwakeService KeepAwake => _keepAwake;

    /// <summary>NVIDIA's default values - what "Restore Defaults" in the control panel sets.</summary>
    public static DisplayPreset DefaultDisplayPreset { get; }
        = new(Brightness: 50, Contrast: 50, Gamma: 1.00, DigitalVibrance: 50, Hue: 0);

    /// <summary>The enabled profiles currently listening for their hotkeys.</summary>
    public IReadOnlyList<Profile> ArmedProfiles
    {
        get { lock (_gate) return _armed.ToList(); }
    }

    /// <summary>Begins listening for global key events.</summary>
    public void Start() => _input.Start();

    /// <summary>
    /// True when at least one enabled profile has a bound hotkey - i.e. something can actually be
    /// triggered. The overlay is only shown while this holds (or a sequence is running).
    /// </summary>
    public bool HasUsableArmedProfile
    {
        get { lock (_gate) return _armed.Any(p => p.Hotkey.IsBound); }
    }

    /// <summary>Raised after the armed set is rebuilt - fired on the caller's thread.</summary>
    public event Action? ArmedProfilesChanged;

    /// <summary>
    /// Rebuilds the armed set from disk. Call after a profile is saved or deleted so hotkey and
    /// enabled changes take effect. The editor autosaves on every change, so this does not stop
    /// a running sequence - unless the save took the running profile out of the armed set
    /// (disabled, deleted or renamed), which stops it. A Test run of an unarmed profile keeps
    /// running. Edits to a running profile apply the next time it starts.
    /// </summary>
    public void OnProfilesChanged()
    {
        string? running;
        lock (_gate)
            running = Engine.State.Current == RunState.Running ? _running?.Name : null;
        bool wasArmed = running is not null && IsArmed(running);

        ReloadArmedProfiles();

        if (wasArmed && !IsArmed(running!))
            Engine.Stop();
    }

    private bool IsArmed(string name)
    {
        lock (_gate)
            return _armed.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal));
    }

    /// <summary>Loads a profile into the engine and starts it - used by the editor's Test button.</summary>
    public void RunProfile(Profile profile)
    {
        LoadIntoEngine(profile);
        Engine.Toggle();
    }

    /// <summary>Sends a press event for <paramref name="key"/>. Used by the Send-Key tool.</summary>
    public void PressKey(Key key) => _input.PressKey(key);

    /// <summary>Sends a release event for <paramref name="key"/>. Used by the Send-Key tool.</summary>
    public void ReleaseKey(Key key) => _input.ReleaseKey(key);

    /// <summary>
    /// Presses <paramref name="key"/> and remembers it as held-by-test-tool, so <see cref="Dispose"/>
    /// can release it on shutdown and Windows isn't left believing the key is still down.
    /// </summary>
    public void HoldKey(Key key)
    {
        _input.PressKey(key);
        lock (_gate)
            _heldByTestTool.Add(key);
    }

    /// <summary>Releases a key previously sent via <see cref="HoldKey"/>.</summary>
    public void ReleaseHeldKey(Key key)
    {
        lock (_gate)
            _heldByTestTool.Remove(key);
        _input.ReleaseKey(key);
    }

    /// <summary>
    /// Monitors whose GDI gamma LUT is writable. A monitor missing from this set still supports
    /// Digital Vibrance and Hue (NVAPI), but Brightness / Contrast / Gamma cannot do anything.
    /// </summary>
    public IReadOnlySet<string> GammaCapableMonitors { get; private set; } = new HashSet<string>();

    /// <summary>True if the given monitor accepts Brightness / Contrast / Gamma changes.</summary>
    public bool SupportsGamma(string? monitorName)
        => monitorName is not null && GammaCapableMonitors.Contains(monitorName);

    /// <summary>
    /// Re-probes one monitor's gamma LUT and updates <see cref="GammaCapableMonitors"/>. The LUT
    /// can appear or disappear while the app is running - it is reset by display events, and a
    /// driver can start or stop honoring it - so the startup probe alone goes stale. Returns
    /// true if the capability changed.
    /// </summary>
    public bool RefreshGammaSupport(string? monitorName)
    {
        if (monitorName is null || !IsNvidiaAvailable || !OperatingSystem.IsWindows())
            return false;

        bool nowSupported = DisplayController.IsGammaSupported(monitorName);
        if (nowSupported == GammaCapableMonitors.Contains(monitorName))
            return false;

        var updated = new HashSet<string>(GammaCapableMonitors, StringComparer.Ordinal);
        if (nowSupported)
        {
            updated.Add(monitorName);
            DiagLog.DisplayGammaAvailable(monitorName);
        }
        else
        {
            updated.Remove(monitorName);
            DiagLog.DisplayGammaUnavailable(monitorName);
        }
        GammaCapableMonitors = updated;
        return true;
    }

    /// <summary>
    /// Probes each monitor's gamma LUT once at startup and records the answer in the log. Driver
    /// reinstalls, HDR and Windows' automatic color management can all take the LUT away, in
    /// which case the sliders would otherwise fail silently.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private void ProbeGammaSupport()
    {
        var capable = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in MonitorIds)
        {
            if (DisplayController.IsGammaSupported(name))
            {
                capable.Add(name);
                DiagLog.DisplayGammaAvailable(name);
            }
            else
            {
                DiagLog.DisplayGammaUnavailable(name);
            }
        }
        GammaCapableMonitors = capable;
    }

    /// <summary>
    /// Last failure reason logged per monitor, so a slider drag emits one warning rather than one
    /// per mouse-move. Reset to null as soon as that monitor applies cleanly again.
    /// </summary>
    private readonly Dictionary<string, string?> _lastDisplayFailure = new(StringComparer.Ordinal);

    /// <summary>Applies a preset to one monitor (used for live preview as sliders move).</summary>
    public void ApplyToMonitor(string monitorName, DisplayPreset preset)
    {
        if (IsNvidiaAvailable && OperatingSystem.IsWindows())
            ApplyAndLog(monitorName, preset);
    }

    /// <summary>Applies each saved preset to its monitor; called when the toggle goes ON.</summary>
    public void ApplyAllDisplayPresets()
    {
        if (!IsNvidiaAvailable || !OperatingSystem.IsWindows())
            return;
        foreach ((string name, DisplayPreset preset) in Settings.DisplayPresets)
            ApplyAndLog(name, preset);
    }

    /// <summary>
    /// Shared apply + log path. Logs the values attempted, then - only when the reason changes -
    /// why the apply did not fully land.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private void ApplyAndLog(string monitorName, DisplayPreset preset)
    {
        DisplayApplyResult result = DisplayController.ApplyToMonitor(monitorName, preset);
        DiagLog.DisplayPresetApplied(monitorName, preset);

        string? reason = result.FailureSummary();
        _lastDisplayFailure.TryGetValue(monitorName, out string? previous);
        if (reason != previous)
        {
            if (reason is not null)
                DiagLog.DisplayPresetPartiallyApplied(monitorName, reason);
            _lastDisplayFailure[monitorName] = reason;
        }
    }

    /// <summary>Restores defaults on every monitor that has a saved preset (toggle OFF).</summary>
    public void RestoreAllDisplayDefaults()
    {
        if (!IsNvidiaAvailable || !OperatingSystem.IsWindows())
            return;
        int count = 0;
        foreach (string name in Settings.DisplayPresets.Keys)
        {
            DisplayController.ApplyToMonitor(name, DefaultDisplayPreset);
            count++;
        }
        DiagLog.DisplayPresetsRestored(count);
    }

    /// <summary>Persists new app-wide settings and notifies listeners (e.g. the overlay).</summary>
    public void UpdateSettings(AppSettings settings)
    {
        Settings = settings;
        _settingsStore.Save(settings);
        DiagLog.SettingsPersisted();
        SettingsChanged?.Invoke(settings);
    }

    /// <summary>
    /// Completes with the next non-modifier key the user presses (modifiers are ignored - hotkey
    /// matching is modifier-agnostic). Backs the config window's "Set hotkey" button; that key
    /// does not trigger a profile.
    /// </summary>
    public Task<Hotkey> CaptureNextHotkeyAsync()
    {
        var capture = new TaskCompletionSource<Hotkey>(TaskCreationOptions.RunContinuationsAsynchronously);
        _hotkeyCapture = capture;
        return capture.Task;
    }

    private void ReloadArmedProfiles()
    {
        var enabled = new List<Profile>();
        foreach (string name in Store.ListProfiles())
        {
            Profile profile;
            try
            {
                profile = Store.Load(name);
            }
            catch
            {
                continue; // skip a malformed profile file rather than fail startup
            }

            if (profile.Enabled)
                enabled.Add(profile);
        }

        lock (_gate)
            _armed = enabled;
        DiagLog.ProfilesReloaded(enabled.Count);
        ArmedProfilesChanged?.Invoke();
    }

    private void OnKeyPressed(object? sender, KeyEventArgs e)
    {
        // Never react to keys we synthesized ourselves.
        if (e.IsSynthetic)
            return;

        // Auto-repeat raises KeyPressed repeatedly while held; remember the down-edge.
        bool alreadyHeld = _keyState.IsHeld(e.Key);
        _keyState.Press(e.Key);

        // While capturing, the first real key becomes the hotkey and is consumed. Modifier keys
        // and the reserved panic key are skipped, so neither can be bound as a profile hotkey.
        if (_hotkeyCapture is { } capture && !IsModifier(e.Key) && e.Key != PanicStopKey)
        {
            _hotkeyCapture = null;
            capture.TrySetResult(new Hotkey(e.Key));
            return;
        }

        if (alreadyHeld)
            return;

        // Panic stop - always halts the engine, whatever profile is running.
        if (e.Key == PanicStopKey)
        {
            DiagLog.PanicStop();
            Engine.Stop();
            return;
        }

        // Matching is modifier-agnostic - only the key matters.
        Profile? match;
        lock (_gate)
            match = _armed.FirstOrDefault(p => p.Hotkey.Matches(e.Key));

        if (match is not null)
        {
            DiagLog.HotkeyTriggered(e.Key, match.Name);
            TriggerProfile(match);
        }
    }

    private void OnKeyReleased(object? sender, KeyEventArgs e)
    {
        if (e.IsSynthetic)
            return;
        _keyState.Release(e.Key);
    }

    private void TriggerProfile(Profile profile)
    {
        bool running = Engine.State.Current == RunState.Running;

        string? current;
        lock (_gate)
            current = _running?.Name;
        bool sameProfile = string.Equals(current, profile.Name, StringComparison.Ordinal);

        if (running && sameProfile)
        {
            Engine.Stop(); // toggle the running profile off
            return;
        }

        if (running)
            Engine.Stop(); // switching profiles - stop the current run first

        LoadIntoEngine(profile);
        Engine.Toggle();
    }

    private void LoadIntoEngine(Profile profile)
    {
        Engine.RootStep = profile.RootStep;
        Engine.DefaultKeyDelay = profile.DefaultKeyDelay;
        lock (_gate)
            _running = profile;
    }

    private void EnsureAtLeastOneProfile()
    {
        if (Store.ListProfiles().Count == 0)
            Store.Save(CreateDefaultProfile());
    }

    private static bool IsModifier(Key key) => key
        is Key.LeftShift or Key.RightShift
        or Key.LeftCtrl or Key.RightCtrl
        or Key.LeftAlt or Key.RightAlt
        or Key.LeftMeta or Key.RightMeta;

    /// <summary>
    /// A starter profile saved on first run: F13 toggles a loop that taps "1" with jitter,
    /// spaced by the sequence-wide default delay.
    /// </summary>
    private static Profile CreateDefaultProfile() => new()
    {
        Name = "Default",
        Hotkey = new Hotkey(Key.F13),
        Enabled = true,
        DefaultKeyDelay = new DelayRange(90, 140),
        RootStep = new LoopStep
        {
            Iterations = null,
            Ordering = SequenceType.Sequential,
            Children = [new KeyTapStep { Key = Key.D1, HoldMinMs = 20, HoldMaxMs = 45 }],
        },
    };

    public void Dispose()
    {
        _input.KeyPressed -= OnKeyPressed;
        _input.KeyReleased -= OnKeyReleased;
        Engine.Stop();

        // Release any keys the Send-Key tool was holding, BEFORE the hook tears down.
        Key[] toRelease;
        lock (_gate)
        {
            toRelease = [.. _heldByTestTool];
            _heldByTestTool.Clear();
        }
        foreach (Key key in toRelease)
            _input.ReleaseKey(key);

        _input.Dispose();
        _updates.Dispose();
        _keepAwake.Dispose();

        if (IsNvidiaAvailable && OperatingSystem.IsWindows())
            DisplayController.Shutdown();
    }
}
