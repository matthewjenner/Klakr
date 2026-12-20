# Klakr

Cross-platform keyboard macro tool for gaming. Single hotkey (typically a remapped mouse side button) toggles a looping key sequence on and off. Two windows: a config editor and a small always-on-top status overlay (green dot = running, red dot = idle).

See `Docs/DESIGN.md` for product detail and `Docs/TECHARCH.md` for the full architecture. `Docs/workplan.md` is the living build tracker - current phase, what's done, what's next, and the decisions log. This file is the quick orientation - read it first.

## Stack

- .NET 10, C#
- Avalonia 12 (UI)
- CommunityToolkit.Mvvm (MVVM source generators)
- SharpHook (input hooks + synthesis; wraps libuiohook)
- NvAPIWrapper.Net (NVIDIA color settings; only loaded if NVAPI is available, gates the Display tab)
- Velopack (in-app update check + release packaging via the `vpk` CLI in CI)
- Microsoft.Win32.Registry (Windows-only, for the Start-with-Windows toggle)
- Direct `kernel32`/`user32` P/Invoke for `SetThreadExecutionState` and `GetLastInputInfo` (Keep Awake)
- System.Text.Json (polymorphic step serialization)
- xunit.v3 + AwesomeAssertions (tests; the Apache-2.0 fork of FluentAssertions, run on Microsoft.Testing.Platform)

## Layout

```
Src/Klakr.Core/             Pure logic - steps, engine, hook abstractions. No UI deps.
Src/Klakr.App/              Avalonia app, SharpHook adapter, ViewModels, Views, platform code.
Tests/Klakr.Core.Tests/     xUnit tests for Core.
Docs/                       DESIGN.md, TECHARCH.md, workplan.md.
Scripts/                    Bash helpers - run.sh (clean+build+run), bump-version.sh.
.github/workflows/          release.yml - reads Directory.Build.props, ships via Velopack.
Directory.Build.props       Single source of truth for the app version.
Directory.Packages.props    Every NuGet version (central package management).
```

## Build & run

```bash
dotnet restore
dotnet build
dotnet run --project Src/Klakr.App
dotnet test

./Scripts/run.sh            # clean + build + run (optional: Debug|Release arg)
```

## Key abstractions

- **`IStep`** - interface for all sequence steps. Implementations: `KeyTapStep`, `DelayStep`, `LoopStep`, `ConditionalBranchStep`. Polymorphically serialized.
- **`SequenceEngine`** - owns running state, executes the step tree on a long-lived `Task`, exposes `Toggle()`.
- **`EngineState`** - observable `Idle` / `Running` state. ViewModels (especially the overlay) bind to it.
- **`IInputHook` / `IInputSimulator`** - abstractions over SharpHook so Core stays platform-free and testable.
- **`KeyState`** - tracks currently-held keys for `ConditionalBranch` to query.
- **`ExecutionContext`** - passed by reference through the step tree; carries the simulator, key state, one `Random` per run, and the sequence-wide default key delay.
- **`SequenceType`** - how a `LoopStep` schedules children: `Sequential`, `Priority` / `ReversePriority` (cascading priority list - `1, 12, 123, ...`), `Burst`. The root loop's `Ordering` is the profile's "sequence type". `LoopStep.InterleavePeriod` (0 = off) pins the top child (bottom for `ReversePriority`) into every Nth slot of the base pattern; a Burst group counts as one slot, and the rhythm carries across passes. **All scheduling lives in `LoopStep.Schedule()`** (a lazy, synchronous enumeration tagged with pass and pinned flag): `ExecuteAsync` runs it and `Engine/SequencePreview` reads it for the editor's preview strip, so never add ordering logic anywhere else.
- **Autosave** - the config editor has no Save button. Every profile edit funnels through `ConfigWindowViewModel.ScheduleAutosave` (400 ms debounce); `StepViewModel.Changed` / `StepListViewModel.Changed` bubble nested step edits up to it. Enable / Disable and hotkey capture save immediately. `FlushPendingSave` runs before switching profile, on close-to-tray and on quit. A rename to a blank or taken name is held back (saved under the old name) - never let a rename overwrite another profile's file. `AppHost.OnProfilesChanged` does not stop the engine unless the save disarmed the running profile.
- **Overlay visibility** - `App.RefreshOverlayVisibility`: shown only while `AppSettings.OverlayVisible` AND (`AppHost.HasUsableArmedProfile` OR the engine is running). The setting is never flipped automatically.
- **`DelayRange`** - a `[min, max]` ms jitter range; used for the profile-wide default key delay and per-`KeyTap` overrides (`DelayAfter`).
- **`Profile`** - persistence model: name, hotkey binding, `Enabled` flag, default key delay, root step. Every enabled profile is armed; `AppHost` runs whichever armed hotkey is pressed (one at a time).

## Conventions

- **MVVM**: ViewModels never reference Views. Use CommunityToolkit.Mvvm `[ObservableProperty]` and `[RelayCommand]` source generators rather than hand-rolling `INotifyPropertyChanged`.
- **Cancellation**: every `IStep.ExecuteAsync` receives a `CancellationToken` and passes it down to children. Never catch `OperationCanceledException` inside a step. Always `await Task.Delay(ms, ct)` - never `Thread.Sleep` anywhere in the engine path.
- **Threading**: SharpHook event handlers must return fast. Don't run engine work in them. State changes originating off the UI thread must be marshaled via `Dispatcher.UIThread.Post(...)` before raising `PropertyChanged`.
- **No platform code in Core**: anything OS-specific (P/Invoke, SharpHook calls, file paths) lives in `Klakr.App`, ideally under `Platform/<OS>/`.
- **Records over classes** for step data when feasible; init-only properties otherwise. Steps should be value-like.
- **Naming**: ViewModels end in `ViewModel`. Views end in `Window` or `View`. Step types end in `Step`.

## Gotchas

- **The GDI gamma ramp is not always available.** Brightness/Contrast/Gamma depend on `SetDeviceGammaRamp`, which some driver/OS states refuse outright - both get and set then return FALSE *with no Win32 error*. **Detect this with a `GetDeviceGammaRamp` read, never with `COLORMGMTCAPS`**: that was measured reporting `CM_NONE` on displays whose ramp reads and writes perfectly, so gating on it disables the sliders on a working system. HDR and Windows 11 "Automatically manage color for apps" do the same. `AppHost.ProbeGammaSupport` probes each monitor at startup into `GammaCapableMonitors`, and `RefreshGammaSupport` re-probes on monitor switch because the LUT can appear or disappear at runtime; the Display tab greys out those three sliders and shows a banner when it fails. DV and Hue go through NVAPI and are unaffected, which is why they can keep working while B/C/G silently do nothing. **NVIDIA Control Panel's own B/C/G sliders can still work when GDI is refused** - it reaches the driver by a private path. There is no reachable alternative, and this has been checked exhaustively - **do not go hunting for it again**: (1) NvAPIWrapper's 682 known function ids contain no desktop gamma-ramp call, only `NvAPI_VIO_SetGamma` for SDI video-I/O boards; (2) `SetScanOutIntensity` is a per-pixel multiply that cannot express contrast or gamma; (3) `nvcpl.dll` *does* export `NvColorGetGammaRamp`/`NvColorSetGammaRamp`, but disassembly shows both ignore their arguments, log the literals `"NvCplApi.cpp"` / `"NOT IMPLEMENTED"`, and unconditionally `xor eax,eax; ret`. NVCP reaches the driver over a private channel we are not going to reimplement. GDI is the only route Klakr has.
- **Avalonia click-through overlay on Windows** requires setting `WS_EX_TRANSPARENT` via P/Invoke *after* the window is shown. Avalonia's transparency settings alone do NOT make a window click-through. See `Platform/Windows/`.
- **macOS Accessibility permission** is required for global hooks and synthetic input. The OS will prompt on first run. Document this in the user-facing README, not only here.
- **Wayland** does not support global hooks or synthetic input the way X11 does. Detect Wayland at startup and surface a clear warning. X11 sessions are supported; Wayland is a known limitation.
- **SharpHook feedback loop check**: confirm that `PostEvent` does not feed back into the listener on each platform. libuiohook flags injected events, so it should not - but verify before relying on it for `ConditionalBranch` logic, otherwise an "if X held" check might see keys we just synthesized.
- **JSON polymorphism**: use stable lowercase `$type` discriminators (`"keyTap"`, `"delay"`, `"loop"`, `"conditionalBranch"`). Profile JSON is user-editable - do not rename discriminators lightly.
- **Jitter randomness**: one `Random` instance per engine run, stored on `ExecutionContext`. Do not `new Random()` per step - they'll seed from the clock and produce correlated values.

## Common tasks

- **Add a new step type**: implement `IStep` in `Klakr.Core/Steps/`, register the type in `JsonPolymorphismOptions`, add a corresponding ViewModel under `Klakr.App/ViewModels/Steps/`, add an editor card template in `ConfigWindow.axaml` (reuse the `StepHeader` template) and a color in `Converters/StepTintConverter.cs`, add Core tests.
- **Change overlay appearance**: edit `OverlayWindow.axaml`. Keep it borderless, transparent-background, topmost, not focusable, click-through. No window chrome.
- **Touch NVIDIA color settings**: per-monitor calls go through `DisplayController.ApplyToMonitor(monitorId, preset)` in `Platform/Windows/Nvidia/`, addressed by *stable monitor id*, never by GDI device name. DV and Hue are NvAPIWrapper (`DisplayApi.SetDVCLevelEx`/`SetHUEAngle`); Brightness/Contrast/Gamma are GDI `SetDeviceGammaRamp` via `Platform/Windows/GammaRamp.cs`. Always guard with `OperatingSystem.IsWindows()` and `AppHost.IsNvidiaAvailable`. `ApplyToMonitor` returns a `DisplayApplyResult` - never discard it; `AppHost.ApplyAndLog` logs `FailureSummary()` (deduped per monitor, so a slider drag emits one warning not hundreds).
- **Identify a monitor**: never key anything on the GDI device name (`\.\DISPLAY16`) - it is positional and renumbers on driver reinstalls and monitor changes, which orphans saved presets and leaves dead entries behind. `Platform/Windows/MonitorIdentity.cs` resolves each display to a `StableId` (EDID hardware id + display UID, e.g. `GBT2716#UID4353`) and a `FriendlyName` (`G34WQC`) via `QueryDisplayConfig`. `NvidiaMonitor` carries all three names; `Id` is the key, `GdiName` is only for gamma-ramp calls in the current session. `AppSettings.DisplayPresets` and `LastDisplayName` are keyed by `StableId`, and `AppHost.MigrateDisplayPresetKeys` rewrites legacy GDI-named keys on load and drops ones that no longer resolve. Stable-id keys are kept even while a monitor is unplugged - that is the point.
- **Add a profile-level setting**: add a property to `Profile`, surface it in `ConfigWindowViewModel` (its `On...Changed` partial must call `ScheduleAutosave`, and `LoadProfile` sets it under `_suppressAutosave`), bind it on the Sequences page, ensure it round-trips through `ProfileStore` serialization, add a test.
- **Where UI goes**: pages are `TabItem.rail` entries in the side rail of `ConfigWindow.axaml`. Anything profile- or sequence-scoped (including the overlay, which only serves sequences) lives on the Sequences page. App-wide settings go on the Settings page (always last). The rail's foot is only engine state plus the Keep Awake / Display preset quick toggles.
- **Styling (the Darkroom look, shared with Modelr)**: `FluentTheme`, always dark, one blue accent. Tokens (`Ground`, `Panel`, `Raised`, `Line`, `Ink`, `Muted`, `Accent`, ...) and style classes (`card`, `well`, `banner info|ready|warn`, `label`, `quiet`, `field`, `keycap`, `pill`, `Button.icon|plain|link|accent`) live in `App.axaml`; use them instead of inline colors. Status colors (green / amber / red / gray) come from `Theme/Tone.cs`; never hard-code a color in a view or view model. Titles use the `Display` font (Space Grotesk, bundled with its OFL license); text is Inter.
- **Add an app-wide setting**: add a property to `AppSettings` (Klakr.App), surface it in `ConfigWindowViewModel`, push changes via `AppHost.UpdateSettings`; it persists to `settings.json` via `SettingsStore`.
- **Change hotkey behavior**: matching lives in `Hotkey.Matches` (key-only - modifier-agnostic by design); capture lives in `AppHost.CaptureNextHotkeyAsync`.
- **Cut a release**: run `./Scripts/bump-version.sh` (default Patch; pass `Minor` or `Major` to bump those), commit, push to `main`. `.github/workflows/release.yml` reads `Directory.Build.props`, skips if a release for that version already exists, otherwise tests + Velopack-packs win-x64 self-contained + uploads to GitHub Releases as `vX.Y.Z`. Plain pushes without a bump are a no-op. CI never commits.
- **Check released versions before bumping / advising on version state**: run `gh release list --limit 5` (or `gh api repos/matthewjenner/Klakr/releases/latest --jq .tag_name`) to see what has actually shipped. Never assume the current `Directory.Build.props` value is unpublished just because you haven't seen it pushed in the current session. If a release for the current version already exists on GitHub, CI will no-op on push and the fix won't ship - you must bump. Applies to this session and any inferences about "the user is on an older version."
- **When to bump the version**: bump whenever a feature or behavior change is complete and will ship - ideally in the same commit as the change. Do NOT bump for docs/memory/comment changes, refactors with no user-visible effect, or in-progress WIP. A docs-only commit pushed without a bump correctly produces no release. The repo MUST be public for the in-app update check to work (unauthenticated GithubSource).
- **Tweak the update check**: `Services/UpdateService.cs` polls GitHub via Velopack (5 s startup delay, hourly cadence, silent on network failures). `LastCheckedUtc` + `LastCheckStatus` snapshot is surfaced on the Settings page. `CheckNowAsync` is called by both the Settings page button and the tray "Check for updates" item. `AppSettings.SkippedUpdateVersion` persists the "Skip this version" choice. Banner state lives on `ConfigWindowViewModel.AvailableUpdateVersion`; the banner sits above every page, inside the `TabControl` template in `ConfigWindow.axaml`.
- **Adjust Keep Awake**: `Services/KeepAwakeService.cs` owns a 5-second poll loop and dispatches per `KeepAwakeMode` (idle-only key send / blind key send / STES / STES-allow-screensaver). Platform helpers in `Platform/Windows/StayAwake.cs` (SetThreadExecutionState) and `Platform/Windows/IdleTime.cs` (GetLastInputInfo). Active hours are a 24-bit mask on `AppSettings.KeepAwakeActiveHoursMask` (bit N = hour N of local day; 0 = always active), matched via `HourMask.Contains` inside `KeepAwakeService.Evaluate`. UI is a 12-column `UniformGrid` of `ToggleButton`s bound to `HourToggleViewModel`s. Timed activation is a checkbox on the tab (not a Start button) - `IsTimedActivationEnabled` calls `ActivateFor` when checked and `ClearTimedActivation` when unchecked; countdown is a `DispatcherTimer`-driven string. State is a tri-state (Off / Armed / Active) surfaced as a colored dot on its rail entry, text in the tray menu, and a quick toggle at the foot of the rail. Poll cadence (5 s) is decoupled from the user-facing interval (default 45 s) so the "send if idle N seconds" guarantee is tight regardless of the user's chosen interval.
- **Add a diagnostic log point**: add a new method to `Services/DiagLog.cs` (with typed params and the format string in its body), pick or add a `LogCategory`, and call it from the relevant site. Never write log strings inline elsewhere - the point of DiagLog is single-source strings, no drift. `DiagLog.Emit` short-circuits when disabled; there is no perf cost for adding call sites in hot paths.
- **Persist a window's position**: use `Views/WindowPlacement.Restore/Snapshot`. Add `WindowX/Y/Width/Height` to `AppSettings` (nullable ints), call `Restore` in the window's `Opened`, call `Snapshot` + `AppHost.UpdateSettings` in `Closing`. `Restore` validates the saved rect lands on a currently-connected screen; falls back silently if not.

## What NOT to do

- **Don't `taskkill` `Klakr.App.exe` before builds.** The user runs only the Velopack-installed release (at `%LocalAppData%\Klakr\...`), not the dev binary in `bin/`. Task-killing does nothing useful for the build and kills the user's actual running app. Just run `dotnet build` directly.
- Don't add mouse-movement or cursor automation (explicit non-goal).
- Don't add anti-cheat evasion logic. Klakr is used at the user's own risk in any given game.
- Don't pull UI dependencies (Avalonia, CommunityToolkit) into `Klakr.Core`. Core must stay pure.
- Don't use `Thread.Sleep` anywhere in the engine path. Cancellation must work mid-delay.
- Don't make the overlay window focusable. It must never steal focus from the active game / app.
- Don't catch `OperationCanceledException` inside steps. Let it bubble to `RunLoop`.

## Open questions / TODO

- Detect Wayland at startup and surface a clear warning dialog.
- System tray icon for restoring the Config window when minimized.
- Profile import/export UI (the JSON files are already portable; this is just convenience).
- Keybinding for "stop all" panic button independent of the main toggle.
