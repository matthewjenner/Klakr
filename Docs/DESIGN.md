# Klakr - Product Design Document

## Overview

Klakr is a cross-platform desktop application for creating and running keyboard macros triggered by a single hotkey (typically remapped from a gaming mouse side button). It targets gamers and power users frustrated with the limited sequencing logic in stock mouse vendor software (Razer Synapse, Logitech G Hub, etc.).

The app consists of two windows:

- **Config window** - sequence editor, hotkey assignment, profile management.
- **Overlay window** - small always-on-top status dot on the primary monitor: green when a sequence is running, red when idle.

## Target user

A gamer or power user who:

- Wants programmable macros more sophisticated than what vendor mouse software provides.
- Is comfortable remapping a side mouse button to a keyboard key in vendor software.
- Wants per-step delay jitter for naturalistic timing.
- Plays games on Windows primarily, but may also use macOS or Linux.
- Wants visual confirmation that a toggled macro is currently active.

## Core features

### Trigger model

- **Toggle activation**: press the bound hotkey to start the macro loop; press again to stop.
- **Single-key hotkey** - matching is modifier-agnostic, so it still toggles while you hold a movement modifier (Shift/Ctrl/Alt).
- **Visual state**: overlay dot reflects running state in real time (target latency < 50 ms from toggle press to dot color change).

### Sequence composition

Sequences are trees of typed steps. Four primitive types:

1. **KeyTap** - Press and release a single key. Optional hold-duration jitter (`holdMinMs` / `holdMaxMs`), plus an optional delay after the key (`delayAfter`) that otherwise falls back to the sequence default.
2. **Delay** - Wait for a duration sampled uniformly from `[minMs, maxMs]`. `minMs == maxMs` gives a fixed delay.
3. **Loop** - Repeats child steps either a fixed count or "until toggled off", scheduling them per its **sequence type** (below). Loops can nest.
4. **ConditionalBranch** - Tests whether a watch-key is currently held; runs `thenSteps` if held, optional `elseSteps` otherwise.

### Sequence type

Every loop - and so every sequence, since the root is a loop - schedules its children one of four ways:

- **Sequential** - every child, top to bottom, then repeat.
- **Priority** - a cascading priority list: each cycle runs the first child, then the first two, then the first three, and so on (`1, 12, 123, ...`), then repeats. The top child runs every pass, the bottom child only on the deepest - importance follows list order.
- **Reverse priority** - the same cascade mirrored from the bottom of the list (`9, 98, 987, ...`).
- **Burst** - each child a fixed number of times before moving to the next.

### Interleave

A loop can also **interleave**: one child is pinned - the top one, or the bottom one for
Reverse priority - and taken out of the base pattern. The base pattern keeps its normal order
over the remaining children, and the pinned child runs in every Nth slot. It is a dropdown:
Off, Every 2nd, Every 3rd, ... Every 10th. Examples at Every 2nd, with four children:

- Sequential: base `1 2 3 4` -> `1 2 1 3 1 4`
- Priority: base without 1 is `2, 23, 234` -> `1 2 1 2 1 3 1 2 1 3 1 4`
- Reverse priority: base without 4 is `3, 32, 321` -> `4 3 4 3 4 2 4 3 4 2 4 1`
- Burst (x3): a whole burst group is one slot -> `1 222 1 333 1 444`

The rhythm carries on across passes rather than restarting, so the pinned child never fires
twice in a row at a pass boundary. With fewer than two children interleave does nothing.
The editor highlights the pinned step (blue outline and a "Pinned" badge), and the highlight
follows it as steps are added, removed or reordered.

### Sequence preview

Pinned under the editor, a strip shows the keys each iteration presses, one row per root
iteration (a pass, or one cascade cycle for the priority types), as chips. It shows at least
5 iterations, or one full cycle of the pattern if that is longer - an interleave whose rhythm
does not line up with the iteration length takes several iterations to come back round (up to
9). Pinned keys are blue; if-key-held branches show as `if Shift?` because which side runs
depends on what is held; delays are omitted. Finite nested loops are expanded inline; an
infinite one is shown for one cycle and marked "repeats forever", ending the preview there
since the run never leaves it. Long rows are capped (300 keys) and scroll sideways.

### Default delay

Each sequence has a default delay applied after every key tap, set at the top of the editor. Any individual key may override it; a key with no override uses the sequence default. Both the default and the overrides are jittered `[min, max]` ranges.

### Profiles

- Named sequences stored as JSON. **Every edit saves automatically** - there is no Save button.
  Typing pauses briefly before writing; a rename to a blank or already-taken name is held back
  with a warning (the rest of the edit still saves) so it can never overwrite another profile.
- Each profile has its own hotkey and an **enabled** flag, flipped by an Enable / Disable button
  that names the action and takes effect immediately. New and duplicated profiles start disabled.
- Edits to a profile that is currently running apply the next time it starts; disabling,
  deleting or renaming the running profile stops it.
- Every *enabled* profile is armed at once - pressing any armed profile's hotkey runs that profile. Only one runs at a time; pressing a different armed hotkey switches to it.
- The editor warns when two enabled profiles share a hotkey.
- Profiles are user-readable / hand-editable on disk.

### Overlay

- Small dot (default ~16 px) at a configurable on-screen spot - a nine-point anchor (corners, edge-centers, center) plus a pixel nudge, so it can sit e.g. just left or right of center. The position persists between runs.
- Green = sequence running. Red = idle.
- **Click-through** - never intercepts mouse clicks meant for games or other apps.
- Always on top of all windows.
- **Follows the profiles**: shown only while the "Show status dot" setting is on *and* at least
  one profile is enabled with a hotkey (or a sequence is running, e.g. a Test run). Enabling the
  first profile brings it up and disabling the last takes it down, so the setting itself never
  needs flipping by hand. Turning the setting off hides it regardless.
- Its settings live in the Sequence tab, under the profile list, since it only serves sequences.

### Display preset (NVIDIA, Windows-only)

- A **Display** tab exposes the NVIDIA "Adjust desktop color settings" sliders per monitor: Brightness / Contrast (0-100%), Gamma (0.30-2.80), Digital Vibrance (0-100%), Hue (0-359°).
- Pick a monitor from a dropdown (remembers the last selection), slide values for live preview, click **Save preset for this monitor** to capture the slider values as that monitor's preset.
- A single **Display preset** toggle in the bottom-right of the action bar flips every monitor-with-a-saved-preset between its preset and the NVIDIA defaults. Toggle state persists; on startup, if it was on, all saved presets are reapplied.
- DV and Hue go through NVAPI; Brightness / Contrast / Gamma go through Windows' GDI gamma ramp (the same mechanism `dccw.exe` uses). The whole tab and toggle are hidden when NVAPI is unavailable.

## User flows

### First-time setup

1. User opens app → Config window appears.
2. User remaps mouse side button to `F13` (or similar) in vendor software.
3. In Klakr, clicks "Set hotkey" → presses `F13` → hotkey is bound.
4. Builds a sequence by adding steps (drag to reorder, click to edit fields inline).
5. Clicks **Enable** (edits have been saving all along) - the overlay dot appears.
6. Minimizes Config window → Overlay remains visible in the chosen corner.
7. Done with the game → clicks **Disable**; with nothing else enabled the overlay goes away too.

### Normal use

1. Overlay shows red dot in corner.
2. User presses side button → dot turns green, sequence begins looping.
3. User presses side button again → dot turns red, sequence stops at the next cancellation point (within ~50 ms even mid-delay).

### Editing mid-session

1. User restores Config window from the system tray or taskbar.
2. Adjusts sequence steps.
3. Changes save as they are made; a running profile picks them up the next time it starts.

## UI / UX notes

- **Config window**: tabs, with a full-width status bar at the bottom (engine state, Keep Awake and Display preset quick toggles). The **Sequence** tab is split: left = profile list, New / Duplicate / Delete and the overlay settings; right = the selected profile (name, Enable / Disable, hotkey, Test, sequence type, interleave, default delay) and the sequence editor. Everything profile-related lives in that tab, so it is out of the way elsewhere.
- **Tree editor**: each step is a row showing a type icon, a one-line summary (e.g. *"Tap W (hold 30-50 ms)"*), and edit fields revealed on click. Indentation reflects nesting. Drag handle on the left.
- **Overlay**: borderless, transparent background, dot only. No window chrome. Right-click (when click-through is temporarily disabled via a modifier, or via tray) opens a context menu: Show Config / Quit.
- **Theme**: follow system theme by default.

## Non-goals (v1)

- Mouse-movement / cursor automation.
- Running two sequences at once. Multiple profiles can be *armed* (each with its own hotkey), but only one executes at a time.
- Recording mode ("record my actions").
- Network features or cloud sync.
- Anti-cheat evasion or anti-detection. This is an automation tool used at the user's own risk in any given game.

## Success criteria (v1)

- A user can build, save, and run a 5-step looping sequence with jitter in under 2 minutes.
- The overlay reflects state changes within 50 ms of a toggle press.
- Toggling off interrupts a long delay within 50 ms (does not wait out the remaining delay).
- Synthesized keys are visible to fullscreen games on Windows.
- App builds and runs on Windows, macOS, and Linux (X11) from a single codebase.
