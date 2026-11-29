# Plan: show in Rhino, Revit and AutoCAD that Caddis is running code

For the person and the agents who implement this. Read first: [AGENTS.md](../../AGENTS.md), and in [Architecture.md](../../Architecture.md)
the sections 7.2 to 7.5 (host interface, runs, session, threads), 9 (panel) and 10 (Rhino, with the current border).
Update this file when a step is done or a decision changes.

**State, as of 2026-12-04:** planned, nothing implemented yet.

## Goal

While Caddis runs F# code, commands or an export, the person working in the app sees it at a glance:
also when the app is behind another window or on another monitor, and when a UI-thread run blocks the app.

- A dark yellow **frame** around the drawing area, with a **label** such as `Caddis running r12 · 4 s`.
- The panel's session row in the same color.
- A progress state and a Caddis badge on the app's **taskbar button**.

When a run waits to start, e.g. in Revit while a dialog is open, the label says so and tells the person what to do.

## Decisions (2026-11-29)

| Decision | Why |
|---|---|
| One implementation for Rhino, Revit and AutoCAD on Windows, in Caddis.Core | The same look and behavior in all apps, tested once in CI |
| The frame is a set of Win32 windows drawn by **its own thread**, never the app's UI thread | It stays visible while a UI-thread run blocks the app and its time keeps counting. It can show a run that waits to start. It costs no viewport redraw. It is not in `caddis_capture_viewport`, see below |
| Same color as Rhino's border today: RGB 210, 160, 0, 4 px at 96 dpi, scaled by the DPI | Yellow means "caution, something else is acting here". Windows uses yellow for its capture border too. Red means an error or a recording. Revit already uses cyan (Temporary Hide/Isolate) and magenta (Reveal Hidden Elements) for its own view frames |
| The frame has a label with "Caddis", the run id and the time | The person sees which run it is and can find it in the panel |
| Also in the panel and on the taskbar button | The panel shows details; the taskbar shows it while the app is minimized or covered |
| Rhino on Mac keeps the `DisplayConduit` of [RunBorder.fs](../../Caddis.Rhino/RunBorder.fs) and gets the label from it | On Mac, AppKit windows can only be driven from the main thread, which a UI-thread run blocks, so there is no own-thread overlay |
| AutoCAD's status bar: **not decided** | See [Open questions](#open-questions) |

## Why its own thread, and what that costs

A frame drawn by the app's UI thread, as the Rhino conduit is today, is painted once before a UI-thread run and then freezes. It can't show a time, can't follow a window that moves, and can't show a run that hasn't started.
An own thread has none of these limits. Its costs are rules the implementation must keep:

1. **No owner window.** A window owned by a window of another thread implicitly attaches the input queues of both threads. A blocked app thread could then stall ours.
   So the frame windows are unowned top-level windows, and the thread keeps them in the right place in the Z-order itself, see [Z-order](#z-order).
   Unowned also means `GetLastActivePopup(mainWindow)`, which `RevitDialogs` and `AutoCADDialogs` use to find dialogs, never returns them.
2. **Never send a message to a window of the app.** `SendMessage`, `GetWindowText` on a window of the process, `SetWindowPos` on the app's windows, `WM_MDIGETACTIVE`: each blocks while the app's UI thread is busy.
   Only use functions that don't send messages: `GetWindowRect`, `IsWindowVisible`, `IsIconic`, `IsHungAppWindow`, `GetWindow`, `GetAncestor`, `GetClassName`, `EnumChildWindows`, `GetDpiForWindow`, `DwmGetWindowAttribute`.
   Only the frame's own windows are moved.
3. **DPI.** The thread sets `SetThreadDpiAwarenessContext(PER_MONITOR_AWARE_V2)` before it creates windows, so `GetWindowRect` of the app's windows returns physical pixels, whatever the app's own DPI awareness.
4. **"Not Responding".** After about 5 s of a blocked UI thread, Windows hides the app's main window and shows a ghost window in its place. Our windows are never ghosted, since our thread keeps running, but the ghost can come above them when clicked. See [Ghost windows](#ghost-windows).
5. **Lifetime.** A background thread, started at the first run, ending with the process. It must never delay the app's exit, see the AutoCAD 2025 exit hang in AGENTS.md.
6. **Errors** on that thread are caught, logged once with `host.LogError`, and turn the indicator off for the rest of the process. The indicator must never fail or delay a run.

## Design

### States and texts

A pure state machine in Core, `RunIndicator`, tested on all target frameworks:

| State | When | Frame label (draft) | Taskbar |
|---|---|---|---|
| `Hidden` | no run, or 1.5 s after the last one ended | | nothing |
| `Waiting run` | the run is current but not `Started` after 500 ms | `Caddis r12 waits for Revit: finish the command or close the dialog` | paused (yellow), badge |
| `Running run` | the run has `Started` | `Caddis running r12 · 4 s`, with `· background` in background mode | indeterminate, badge |
| `Finished run` | the run completed, for 1.5 s | `Caddis r12 finished` | badge only |

- The time is shown from 1 s on and updated every second.
- Command runs read `Caddis running commands c13 · 2 s`. Exports read `Caddis exporting x14`.
- The waiting hint is the app's own text, a new field of `HostInfo`. Revit names the command or dialog, as its MCP instructions do. Other apps can use a generic "waits for <app>".
- **Why it lingers:** most runs take less than 100 ms. Without the 1.5 s linger, they would flash for a single frame, and a series of runs would flicker. The copies of Claude in Chrome's glow fade 2.5 s after the last action for the same reason.
- A new run replaces `Finished` at once.
- `caddis_check` and `caddis_capture_viewport` are not runs and show nothing, as today in Rhino.

### Run events in FsiHost

The indicator and the panel need to know when the current run changes. `FsiHost` gets an event, e.g. `RunChanged: IEvent<Run>`. It is raised:
- when a run becomes the current one, in `Evaluate` and `StartHostRun`;
- when the evaluation thread sets `Started`;
- after `Complete`.

It is raised outside FsiHost's lock, on whichever thread caused the change, so handlers must return at once: they only post to the frame thread or to Avalonia's dispatcher.

### Host interface

A new member of `ICaddisHost` in [Model.fs](../../Caddis.Core/Model.fs), so that Core drives the indicator and each app only says where to draw:

```fsharp
/// How the app shows that a run is in progress.
type RunIndicatorSupport =
    /// No indicator, e.g. HeadlessHost.
    | NoIndicator
    /// Caddis.Core draws the frame and sets the taskbar. Both functions are called on the frame's own thread,
    /// so they may only use Win32 functions that send no messages, or return handles the host cached on its UI thread.
    | Win32Frame of mainWindow: (unit -> nativeint) * targets: (unit -> nativeint list)
    /// The app draws the state itself, e.g. Rhino on Mac with its conduit. Called on any thread.
    | CustomIndicator of (RunIndicatorState -> unit)
```

`targets` lists the windows to frame. The label goes on the first one. `mainWindow` owns the taskbar button.
This touches every host and `HeadlessHost`, see section 7.2 of Architecture.md.

### The frame thread

New files in Caddis.Core, compiled after `FsiHost.fs` and before `Service.fs`:
- `Indicator/Win32.fs`: P/Invoke for user32, gdi32 and dwmapi, plus the `ITaskbarList3` `ComImport` interface. All of it is Windows-only and guarded by an OS check, since Core also runs in Rhino on Mac.
- `Indicator/RunFrame.fs`: the frame thread.
- `Indicator/Taskbar.fs`: the taskbar button.
- `Indicator/RunIndicator.fs`: the states, the texts, and the wiring to `RunChanged`.

**Thread:**
- A background STA thread named `Caddis run frame`, created at the first run and running a `GetMessage` loop.
- Other threads give it work through a `ConcurrentQueue` and a `PostMessage(WM_APP)` to a message-only window (parent `HWND_MESSAGE`), which also owns the timers.

**Windows:**
- For each target: four bar windows, plus one label window on the first target. Five plain windows need no window region and no per-pixel alpha.
  A single layered window with per-pixel alpha over a 4K drawing area would be a 30 MB surface.
- Class `CaddisRunFrame`. Style `WS_POPUP`; extended style `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, with `SetLayeredWindowAttributes` at alpha 255.
  This makes them click-through, never activated, and absent from Alt+Tab and the taskbar.
- Painted in `WM_PAINT`: the bars with `FillRect`; the label with `FillRect` and `DrawText` in Segoe UI 9 pt scaled by the DPI, near-black text (RGB 32, 32, 32) on the frame color.
- Keep the `WndProc` delegate in a static field, so the GC doesn't collect it.
- Windows are created when the frame shows and destroyed when it hides, which also places them on the current virtual desktop.

**Geometry:**
- The bars lie inside the edge of the target's `GetWindowRect`, as Rhino's border and Revit's view frames do. They cover a 4 px strip at the edges, e.g. the bottom of Revit's view control bar, but clicks pass through them.
- The label hangs from the middle of the top bar, like a tab.
  The top left has Revit's own mode labels, AutoCAD's viewport controls and Rhino's viewport title. The top right has the ViewCube and navigation bar. The bottom has Revit's view control bar, AutoCAD's UCS icon and Rhino's tabs.

#### Z-order

Each frame sits directly above the top-level window of its target, `root = GetAncestor(target, GA_ROOT)`. That puts it below everything above that window: other apps, the app's own floating palettes and menus. It also works for Rhino's floating viewports and AutoCAD's floating drawing windows.

- **Placing a frame:** use `DeferWindowPos` for the frame's windows, inserted after the window directly above `root`. That is `GetWindow(root, GW_HWNDPREV)`, skipping our own and topmost windows, or `HWND_TOP` if there is none. Always pass `SWP_NOACTIVATE`.
- **Following the target:** while a frame is shown, `SetWinEventHook` with `WINEVENT_OUTOFCONTEXT` watches:
  - `EVENT_SYSTEM_FOREGROUND`, because the activated app brings its window above our frame;
  - `EVENT_OBJECT_LOCATIONCHANGE` of `root` and the targets;
  - `EVENT_SYSTEM_MINIMIZESTART` and `EVENT_SYSTEM_MINIMIZEEND`.
- **Safety timer:** every 250 ms the thread checks the rectangles, the Z-order, the visibility and the cloaking, calls `targets()` again, and checks for a ghost. A missed event then costs at most 250 ms.
- **The frame hides while:** `root` is minimized, invisible or cloaked (`DWMWA_CLOAKED`, e.g. on another virtual desktop), or the target's rectangle is empty.
  If our windows become cloaked while `root` is not, they are recreated.

#### Ghost windows

When `IsHungAppWindow(root)` is true, the thread looks for a top-level window of class `Ghost` with the rectangle of `root`, and places the frame above it. After 5 s of a UI-thread run, the label adds `· <app> waits for it`, so the person knows why the app is "Not Responding". Verify this in step 0.

#### Captures

Revit's `Document.ExportImage`, AutoCAD's `Document.CapturePreviewImage` and Rhino's `RhinoView.CaptureToBitmap` render the view themselves, without the windows on the screen. So the frame is never in `caddis_capture_viewport`, and Rhino on Windows no longer needs the `m_ptr` check. Screen shares and recordings do show the frame, which is intended.

### Taskbar button

- `ITaskbarList3` is created and initialized with `HrInit` on the frame thread. Failures are ignored, e.g. on a CI machine without Explorer.
- `Running`: `SetProgressState(mainWindow, TBPF_INDETERMINATE)`.
- `Waiting`: `TBPF_PAUSED` with `SetProgressValue(1, 1)`, a full yellow bar.
- `Finished`: `TBPF_NOPROGRESS`.
- From `Waiting` or `Running` until the frame hides: `SetOverlayIcon(mainWindow, badge, label)`, with the label as the text for screen readers. When the frame hides: `SetOverlayIcon(mainWindow, null, null)`.
- The badge is an `.ico` with 16, 20, 24 and 32 px, made from [logo.png](../img/logo.png) with `makeAllSizes.ps1`. It is an embedded resource of Caddis.Core, loaded with `CreateIconFromResourceEx`, so it needs no System.Drawing.
- Limits:
  - If the app sets its own taskbar progress during a run, the last call wins. Caddis clears only what it set.
  - Windows may hide badges: the setting "Show badges on taskbar apps", or small taskbar buttons on Windows 10.

### What each app frames

| App | Main window, for the taskbar | Targets | Verify in step 0 |
|---|---|---|---|
| Revit | `UIApplication.MainWindowHandle`, already cached at start in [Addin.fs](../../Caddis.Revit/Addin.fs) | The `MDIClient` child of the main window, the area of all open views, found by class name with `EnumChildWindows` | The class name in Revit 2024 and 2026; that the area excludes the project browser and properties; tiled views |
| AutoCAD | `Application.MainWindow.Handle`, already cached in [Extension.fs](../../Caddis.AutoCAD/Extension.fs) | The active drawing's window, `Document.Window.Handle`, cached on the main thread at `DocumentActivated` and at start. Floating drawing windows work, since `root` is then their own window | Whether that window includes the file tabs and layout tabs, or whether `MDIClient` fits better |
| Rhino on Windows | `RhinoApp.MainWindowHandle()` | The window that holds the docked viewports, with the label, and each floating viewport, without. Taken from `RhinoView.Handle` and cached on the UI thread at Rhino's view events | The parent of the view windows; a maximized viewport; a layout; Rhino 9 |
| Rhino on Mac | none | `CustomIndicator`: the existing conduit, plus the label drawn with `Draw2dText` at the top middle. It can't update the time while a run blocks the UI thread | |
| Headless | | `NoIndicator`. Tests use their own Win32 window as target, see [Tests](#tests) | |

### Rhino changes

On Windows:
- Remove the `RunBorder.show` calls from `BeforeRun` and `AfterRun` ([RhinoHost.fs:614](../../Caddis.Rhino/RhinoHost.fs#L614), [637](../../Caddis.Rhino/RhinoHost.fs#L637)), the export ([354](../../Caddis.Rhino/RhinoHost.fs#L354), [378](../../Caddis.Rhino/RhinoHost.fs#L378)) and command runs ([524](../../Caddis.Rhino/RhinoHost.fs#L524), [555](../../Caddis.Rhino/RhinoHost.fs#L555)). Core shows the frame for all of them now.
- Keep the redraw after every run, which re-enables drawing a script may have turned off.
- The redraw of all views **before** each run goes away, which makes runs faster in heavy models.

On Mac, `RunBorder` stays, driven by `CustomIndicator` instead of the host's own calls.

### Panel

In [PanelView.fs](../../Caddis.UI/PanelView.fs):
- While a run is waiting or running, `refreshSession` gives the session row (`fsiDot`, `fsiStatus`) the frame color as background.
- Its text comes from the same function as the label, so the panel and the frame always say the same thing. A waiting run in Revit then shows the hint there too.
- The panel refreshes at once on `RunChanged`, with `Dispatcher.UIThread.Post`, instead of only on its 1 s timer.
- **Limit:** in UI-thread mode the panel runs on the app's UI thread too, so it can't repaint during a run, and usually shows a run only once it has ended. That is why the frame and the taskbar matter.
- Check the contrast in the light and dark theme, with Avalonia 11 (net48) and 12. Use one color constant for the frame, the label and the panel. Compare it with the yellow the run list already uses for the time of a running run.

### Setting

If decided, see [Open questions](#open-questions):
- `showRunIndicator`, default `true`, turns off the frame and the taskbar together.
- A checkbox in the panel.
- A row in the settings table of README.md.

## Steps

0. **Look at the window trees** in Revit 2024 and 2026, AutoCAD 2025 and Rhino 8 on Windows. Use Spy++, or a Caddis run that lists child windows with `EnumChildWindows`, `GetClassName` and `GetWindowRect`, which send no messages.
   Also test a plain unowned popup above Revit's main window during a 10 s `Thread.Sleep` in UI-thread mode: does the ghost cover it, and is its class `Ghost`? Write the findings into this file.
1. **Core: run events** in `FsiHost`: `RunChanged` for F# runs, command runs and exports, with tests.
2. **Core: `RunIndicator`**: the states, the 500 ms wait, the 1.5 s linger and the texts, as pure functions with an injected clock. Tests run on all frameworks.
3. **Core: the frame thread**, with the Windows tests below.
4. **Core: the taskbar button.**
5. **Host interface:** `RunIndicatorSupport` and the waiting hint in `HostInfo`; `HeadlessHost` uses `NoIndicator`.
6. **Revit:** targets, hint, test in Revit 2024 (net48) and 2026.
7. **AutoCAD:** targets, hint, test in AutoCAD 2025.
8. **Rhino:** targets on Windows, `CustomIndicator` on Mac, remove the old calls, test in Rhino 8 (net8 and net48).
9. **Panel**, with UI tests for the colors and texts of the session row.
10. **Setting**, if decided.
11. **Docs:**
    - Architecture.md: a new section 7.x "Run indicator", plus the host interface table in 7.2, the panel in 9, the border in 10, and sections 11, 12, 14 (tests) and 16 (risks).
    - README.md features and settings.
    - Caddis.Rhino/README.md and its screenshots of the run border.
    - CHANGELOG.md under `## [Unreleased]`, one line per bullet, same line endings.
    - AGENTS.md: add "the frame thread never sends messages to the app's windows" to the constraints.

## Tests

Automated, in Caddis.Core.Tests:
- **States and texts:** all transitions with a fake clock: waiting after 500 ms, linger, a new run during the linger, command runs, exports, background mode. All frameworks.
- **Frame (Windows only, net8.0, net10.0, net48):** a test thread creates a plain Win32 window as target. The tests check that:
  - the frame windows exist with class `CaddisRunFrame` and the right rectangles at the target's DPI;
  - they follow a move and a resize within 300 ms;
  - they hide when the target is minimized and come back when it is restored;
  - they are gone after the linger;
  - a destroyed target hides the frame without an exception.
- **Taskbar:** calls don't throw where there is no Explorer.
- **HeadlessHost:** shows nothing, and all existing tests still pass. `DisableTestParallelization` is already set.

By hand, in each app:
- **UI-thread run:** `Thread.Sleep 10000`: frame, label and time count; "Not Responding" after 5 s; clicking the ghost.
- **Background run:** move, resize, maximize and minimize the app during the run; a second monitor with another DPI; another app's window partly over the app.
- **Floating windows:** the app's floating palettes stay above the frame; the Caddis panel floating; Rhino's floating viewports and AutoCAD's floating drawing windows.
- **Revit waiting:** open Options, then eval: the label shows the waiting hint; close the dialog and the run starts.
- **AutoCAD commands:** `caddis_command` with a command that waits for input, until it is cancelled.
- **Exports:** an export in each app.
- **Captures:** `caddis_capture_viewport` during a background run shows no frame.
- **Taskbar:** progress and badge on the taskbar button, also while the app is minimized.
- **Desktops:** a virtual desktop switch during a run.
- **Exit:** exiting the app during a background run.
- **Rhino on Mac:** the conduit with its label.

## Open questions

1. **AutoCAD status bar:** not decided yet. A pane through the public `Application.StatusBar.Panes` is possible, but AutoCAD's UI thread draws it, so during a UI-thread run it freezes like the panel. It adds little to the frame and the taskbar. A permanent pane such as "Caddis on 7830" that opens the panel would show the server's state rather than the runs. Suggestion: decide after the frame is in use.
2. **Linger:** is 1.5 s right?
3. **Setting:** a setting to turn the indicator off? Suggestion: yes, on by default.
4. **Rhino's floating viewports:** frame them too? Suggestion: yes, without a label.
5. **Clickable label:** clicking it could open the panel, or cancel a background run. The label window would then not be click-through. Suggestion: later.
6. **Waiting delay:** is showing the waiting state after 500 ms right?
7. **Mac badge:** a Dock badge for Rhino on Mac (`NSDockTile.badgeLabel`). Suggestion: later.

## Risks

- **Z-order:** if an event is missed, the frame can be hidden behind the app or above a window that covers it for up to 250 ms.
- **Ghost windows** are undocumented: class name, position and timing are as observed, see step 0.
- **Taskbar progress** can conflict with the app's own progress.
- **Screen readers** see the frame windows. Give them names, e.g. "Caddis run indicator", and keep them disabled.
- **Viewports:** windows over a DirectX viewport may turn off independent flip while the frame shows. No visible effect is expected.
