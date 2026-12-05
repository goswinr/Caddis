# Plan: show in Rhino, Revit and AutoCAD that Caddis is running code

For the person and the agents who implement this. Read first: [AGENTS.md](../../AGENTS.md), and in [Architecture.md](../../Architecture.md)
the sections 7.2 to 7.5 (host interface, runs, session, threads), 9 (panel) and 10 (Rhino, with the current border).
Update this file when a step is done or a decision changes.

**State, as of 2026-12-05:** Steps 0 to 11 are implemented and released in 0.3.10. Automated tests pass on net8.0, net10.0 and net48 (Core) and net8.0 and net10.0 (UI).
Tested by hand in Rhino 8 on .NET 8 and on .NET Framework, Revit 2026.5 and AutoCAD 2025 on Windows, see [Results](#results-2026-12-05). Not tested: Mac, Revit 2024 and 2025, Rhino 9, a ghost window, a second monitor, virtual desktops.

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
| The setting `showRunIndicator`, on by default, with a checkbox in the panel (2026-12-05) | The suggestion of open question 3: a way out if the frame disturbs. It turns off the frame, the badge and the panel's label together |
| Rhino's floating viewports get a frame without label (2026-12-05) | The suggestion of open question 4 |
| A ghost window is found with `GhostWindowFromHungWindow` (2026-12-05) | Exported by user32 since Vista but not documented. It names the ghost of exactly the hung window, which rectangles and classes can't. Without it the frame stays with the hung window |
| The frame thread pulls the current state instead of a queue of updates (2026-12-05) | Other threads only post `WM_APP`, coalesced; the thread reads `RunIndicator.State` when it gets to it, so it never draws an outdated state |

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
4. **"Not Responding".** Windows may show a ghost window when the app stops processing messages. A long command can keep processing messages throughout the run. See [Ghost windows](#ghost-windows).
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
- A new run replaces `Finished` as soon as it starts. While it waits less than 500 ms, the previous run stays shown as finished during its linger, so the frame doesn't disappear for a moment between two runs (2026-12-05).
- `caddis_check` and `caddis_capture_viewport` are not runs and show nothing, as today in Rhino.

### Run events in FsiHost

Give each accepted run a monotonically increasing generation under the same lock that makes it current. Publish an immutable snapshot with the generation, run id, kind, mode, phase and transition time. Publish these `FsiHost.RunChanged` events outside the lock.

- `Accepted` when `Evaluate` or `StartHostRun` takes the current-run slot.
- `Started` when the evaluation or host thread picks up the run, before it executes the work.
- `Completed` only when `Run.Complete` returns `true`, including the cancellation path in `Abandon`. An abandoned worker that returns later gets `false`.

`finishRun` frees the slot before calling `Complete`, so run B can start before run A publishes its completion. Apply only the newest generation and advance phases within it. Keep the generation and last phase even after the linger expires. Check them again when a posted update or a waiting, elapsed-time or linger timer fires. A late update for A must leave B's label, panel and taskbar intact. [FsiHost.fs](../../Caddis.Core/FsiHost.fs#L436)

Windows posts to the frame thread and the panel posts to Avalonia's dispatcher. On Mac, deliver the start of UI-thread work inline so Rhino can paint before the work blocks its UI thread.
`Started` is published before `CannotRunReason`, so a rejected run shows as running for a moment, then finished.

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
    /// The app draws the state itself. A UI-thread start is delivered inline before the work begins.
    /// Other updates can arrive on any thread.
    | CustomIndicator of (RunIndicatorState -> unit)
```

`targets` lists the windows to frame. The label goes on the first one. `mainWindow` owns the taskbar button.
This touches every host and `HeadlessHost`, see section 7.2 of Architecture.md.
Declare `RunIndicatorState` and the run-event data in `Model.fs` before `RunIndicatorSupport` and `ICaddisHost`, so F# can compile both the interface and `FsiHost`.

### The frame thread

New files in Caddis.Core, compiled after `FsiHost.fs` and before `Service.fs`:
- `Indicator/RunIndicatorModel.fs`: the pure state machine and the label texts, before the frame, which needs the hung hint. (2026-12-05)
- `Indicator/Win32.fs`: P/Invoke for user32, gdi32 and dwmapi, plus the `ITaskbarList3` `ComImport` interface. All of it is Windows-only and guarded by an OS check, since Core also runs in Rhino on Mac.
- `Indicator/Taskbar.fs`: the taskbar button.
- `Indicator/RunFrame.fs`: the frame thread.
- `Indicator/RunIndicator.fs`: applies the transitions of `RunChanged`, drives the frame or the custom indicator, and gives the panel its state.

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
- **The frame hides while:** its effective root (the target root or its verified ghost) is minimized, invisible or cloaked (`DWMWA_CLOAKED`, e.g. on another virtual desktop), or the target's rectangle is empty. Continue checking visibility while the run state calls for a frame so it returns on restore. Taskbar progress and the badge follow the run state independently.
  If our windows become cloaked while `root` is not, they are recreated.

#### Ghost windows

During a UI-thread run, add `· <app> waits for it` while `IsHungAppWindow(root)` reports the host window as unresponsive. Remove the hint when it responds again. Windows controls the detection interval. [IsHungAppWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-ishungappwindow)

Two maximized windows on the same monitor can have identical rectangles. Before placing a frame above a ghost, step 0 must establish how to verify that the ghost belongs to the exact target root. Class and geometry alone cannot establish that association. If the association is unavailable or ambiguous, keep the normal placement and visibility rules for the original root. The taskbar still shows the run.

#### Captures

Revit's `Document.ExportImage`, AutoCAD's `Document.CapturePreviewImage` and Rhino's `RhinoView.CaptureToBitmap` render the view themselves, without the windows on the screen. So the frame is never in `caddis_capture_viewport`, and Rhino on Windows no longer needs the `m_ptr` check. Screen shares and recordings do show the frame, which is intended.

### Taskbar button

- `ITaskbarList3` is created and initialized with `HrInit` on the frame thread. Failures are ignored, e.g. on a CI machine without Explorer.
- `Running`: `SetProgressState(mainWindow, TBPF_INDETERMINATE)`.
- `Waiting`: `TBPF_PAUSED` with `SetProgressValue(1, 1)`, a full yellow bar.
- `Finished`: `TBPF_NOPROGRESS`.
- Show the badge in `Waiting`, `Running` and `Finished` with `SetOverlayIcon(mainWindow, badge, label)`. The label supplies the text for screen readers. Clear the badge when the run state reaches `Hidden` after the linger. Minimizing, cloaking or losing a drawing target affects only the frame.
- Extend the logo script to generate an embedded `.ico` with 16, 20, 24 and 32 px images. Select the entry for the desired size from the ICO directory. Pass that entry's image bytes and length to `CreateIconFromResourceEx`, which expects one `RT_ICON` payload. Release the resulting handle with `DestroyIcon` when it is no longer needed. [Logo script](../img/makeAllSizes.ps1) · [CreateIconFromResourceEx](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-createiconfromresourceex)
- Limits:
  - The host and Caddis share the main window's progress and overlay. The API has no ownership check. For example, if the host publishes progress just before Caddis enters `Finished`, Caddis's `TBPF_NOPROGRESS` clears the host's progress. Write progress only on state changes. [ITaskbarList3](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-itaskbarlist3)
  - Windows may hide badges: the setting "Show badges on taskbar apps", or small taskbar buttons on Windows 10.

### What each app frames

| App | Main window, for the taskbar | Targets | Verify in step 0 |
|---|---|---|---|
| Revit | `UIApplication.MainWindowHandle`, already cached at start in [Addin.fs](../../Caddis.Revit/Addin.fs) | Identify drawing-area windows using the view rectangles returned by Revit in API context. Cache verified handles for the frame thread. | Revit 2024, 2025.5 and 2026, with a single view and tiled views. Exclude the Project Browser and Properties palette. |
| AutoCAD | `Application.MainWindow.Handle`, already cached in [Extension.fs](../../Caddis.AutoCAD/Extension.fs) | The active drawing's window, `Document.Window.Handle`, cached on the main thread at `DocumentActivated` and at start. Floating drawing windows work, since `root` is then their own window | Whether that window includes the file tabs and layout tabs, or whether `MDIClient` fits better |
| Rhino on Windows | `RhinoApp.MainWindowHandle()` | The window that holds the docked viewports, with the label, and each floating viewport, without. Taken from `RhinoView.Handle` and cached on the UI thread at Rhino's view events | The parent of the view windows; a maximized viewport; a layout; Rhino 9 |
| Rhino on Mac | none | `CustomIndicator`: the existing conduit, plus the label drawn with `Draw2dText` at the top middle. It can't update the time while a run blocks the UI thread | |
| Headless | | `NoIndicator`. Tests use their own Win32 window as target, see [Tests](#tests) | |

**Revit observation, 2026-12-04.** The inspected Revit 2025.5 instance (build 25.5.10.17) had 83 windows in the enumeration, including the main window. None was an `MDIClient`. A visible `AfxFrameOrView140u` child is a candidate in that layout.

**Step 0, 2026-12-05:**
- **Revit 2026.5** (26.5.0.55): `UIView.GetWindowRectangle` equals the `GetWindowRect` of an `AfxFrameOrView140u`, read on Revit's UI thread, exactly, for a single sheet and for four tiled views. Its parent, the view's MDI child frame, is 17 px larger: the scroll bars. So the exact match frames the drawing area without the scroll bars, the Project Browser and Properties stay outside.
- **AutoCAD 2025** (R25.0.189): `Document.Window.Handle` is the maximized MDI child, `(-8, 151, 3064, 2087)` in a main window at `(-8, -8, 3840, 2168)`: its frame reaches outside the visible area and over the file tabs. The `MDIClient` and the drawing's view, an `Afx:...:28` window with an `ACADDM_CHILD_DXGI_FLIP_MODE_VIEW_CLASS` child, are both `(0, 182, 3056, 2079)`, the drawing area without the file tabs; the layout tabs are in the status bar below. Caddis frames the largest visible descendant of the drawing's window, which also works for floating drawing windows.
- **Rhino 8** (8.x on .NET 8 and .NET Framework): `RhinoView.Handle` is an `Afx:...:28` window, in an MDI child frame, in the `MDIClient`, which holds all docked viewports. A floating viewport is an `AfxFrameOrView140u` top-level window owned by Rhino's main window.
- **Ghost windows**: not seen. Windows creates a ghost only after someone clicks the hung window, which these tests didn't do. `IsHungAppWindow` reported each app as hung about 5 s into a blocking run.

In step 0, read the drawing areas with `GetOpenUIViews()` and `UIView.GetWindowRectangle()` in Revit API context, as Caddis already does for viewport capture. Compare the native window rectangles in the same screen coordinates and DPI. Refresh the cached handles in API context when views or their layout change. If a target cannot be identified, omit its frame and keep the taskbar indicator. [RevitHost.fs](../../Caddis.Revit/RevitHost.fs#L297)

### Rhino changes

On Windows:
- Remove the `RunBorder.show` calls from `BeforeRun` and `AfterRun` ([RhinoHost.fs:614](../../Caddis.Rhino/RhinoHost.fs#L614), [637](../../Caddis.Rhino/RhinoHost.fs#L637)), the export ([354](../../Caddis.Rhino/RhinoHost.fs#L354), [378](../../Caddis.Rhino/RhinoHost.fs#L378)) and command runs ([524](../../Caddis.Rhino/RhinoHost.fs#L524), [555](../../Caddis.Rhino/RhinoHost.fs#L555)). Core shows the frame for all of them now.
- Keep the redraw after every run, which re-enables drawing a script may have turned off.
- The redraw of all views **before** each run goes away, which makes runs faster in heavy models.

On Mac, `CustomIndicator` sets the conduit's label, enables it and redraws the views synchronously when `Started` arrives on Rhino's UI thread. For a UI-thread evaluation, a command run or an export, the first paint must finish before the work begins. Posting it would leave it queued behind the work. Reuse the synchronous redraw in `RunBorder.show` once per start. For updates arriving from another thread, marshal to Rhino's UI thread and recheck the run generation and phase before drawing. Keep the existing capture and print exclusions. [RunBorder.fs](../../Caddis.Rhino/RunBorder.fs#L56)

### Panel

In [PanelView.fs](../../Caddis.UI/PanelView.fs):
- While a run is waiting or running, `refreshSession` gives the session row (`fsiDot`, `fsiStatus`) the frame color as background.
- Its text comes from the same function as the label, so the panel and the frame always say the same thing. A waiting run in Revit then shows the hint there too.
- Post a refresh on `RunChanged` with `Dispatcher.UIThread.Post`. Read the latest indicator state when the callback executes so a delayed refresh displays the current run.
- **Limit:** in UI-thread mode the panel runs on the app's UI thread too, so it can't repaint during a run, and usually shows a run only once it has ended. That is why the frame and the taskbar matter.
- Check the contrast in the light and dark theme, with Avalonia 11 (net48) and 12. Use one color constant for the frame, the label and the panel. Compare it with the yellow the run list already uses for the time of a running run.

### Setting

If decided, see [Open questions](#open-questions):
- `showRunIndicator`, default `true`, turns off the frame and the taskbar together.
- A checkbox in the panel.
- A row in the settings table of README.md.

## Steps

0. **Done.** **Verify the window targets** in Revit 2024, 2025.5 and 2026, AutoCAD 2025 and Rhino 8 on Windows. In Revit, match the native rectangles against the API drawing areas for single and tiled views. Use Spy++ or enumerate child windows with `EnumChildWindows`, `GetClassName` and `GetWindowRect`. [Revit 2025.5 observation](#what-each-app-frames)
   Test an unowned popup during a blocking UI-thread run. Record whether a ghost appears and how to verify its association with the target root. Exercise the fallback with two maximized windows sharing the same bounds.
1. **Done.** **Core run events.** Define the event data in `Model.fs` and publish generation-tagged transitions for F# runs, commands and exports, including abandonment.
2. **Done.** **Core state machine.** Declare `RunIndicatorState` before the host interface. Implement the 500 ms wait, elapsed time, 1.5 s linger and labels as pure functions with an injected clock. Test out-of-order delivery on every framework.
3. **Done.** **Core: the frame thread**, with the Windows tests below.
4. **Done.** **Core taskbar button.** Load the selected icon image and drive progress and the badge from the run state across minimize and restore.
5. **Done.** **Host interface:** `RunIndicatorSupport` and the waiting hint in `HostInfo`; `HeadlessHost` uses `NoIndicator`.
6. **Done, tested in Revit 2026.5 only.** **Revit.** Implement the targets verified in step 0 and the waiting hint. Test in Revit 2024 (net48), 2025.5 and 2026.
7. **Done.** **AutoCAD:** targets, hint, test in AutoCAD 2025. No hint: AutoCAD's runs wait only for a dialog or a command, and the generic text says enough.
8. **Done, not tested on Mac.** **Rhino.** Replace the Windows conduit calls with the frame. Test Rhino 8 on Windows with net8 and net48. On Mac, verify the synchronous first paint of the conduit for scripts, commands and exports.
9. **Done.** **Panel**, with UI tests for the colors and texts of the session row. The run list's `running ..` uses the same yellow now.
10. **Done.** **Setting**, decided as suggested.
11. **Done**, without new screenshots. **Docs:**
    - Architecture.md: a new section 7.x "Run indicator", plus the host interface table in 7.2, the panel in 9, the border in 10, and sections 11, 12, 14 (tests) and 16 (risks).
    - README.md features and settings.
    - Caddis.Rhino/README.md and its screenshots of the run border.
    - CHANGELOG.md under `## [Unreleased]`, one line per bullet, same line endings.
    - AGENTS.md: add "the frame thread never sends messages to the app's windows" to the constraints.

## Tests

Automated, in Caddis.Core.Tests:
- **States and texts:** all transitions with a fake clock: waiting after 500 ms, linger, a new run during the linger, command runs, exports, background mode. All frameworks.
- **Event ordering.** Deliver A's completion and timer callbacks after B has started. B must keep its running label and taskbar state. Deliver a delayed start after completion of the same generation and verify it stays finished or hidden. Abandon a run, then let its old worker finish and assert it published exactly one completion.
- **Frame (Windows only, net8.0, net10.0, net48):** a test thread creates a plain Win32 window as target. The tests check that:
  - the frame windows exist with class `CaddisRunFrame` and the right rectangles at the target's DPI;
  - they follow a move and a resize within 300 ms;
  - they hide when the target is minimized and come back when it is restored;
  - they are gone after the linger;
  - a destroyed target hides the frame without an exception.
- **Taskbar.** Record the calls across a run that starts or finishes while minimized. The badge lasts through `Finished`, clears once when the linger expires, and survives frame hide and restore during the run. On Windows, load each requested image size from the embedded ICO and check that it produces a valid icon handle. Exercise the no-Explorer path separately.
- **HeadlessHost:** shows nothing, and all existing tests still pass. `DisableTestParallelization` is already set.

By hand, in each app:
- **UI-thread run on Windows.** Run `Thread.Sleep 10000` and watch the label count while the UI is blocked. If Windows reports the root as hung, check the hint. If it creates a verified ghost, click it and check placement. Repeat with a long command that keeps processing messages and verify the ordinary running label persists while the app responds.
- **Ghost placement.** With two maximized windows of equal bounds, check that the frame never appears over an unrelated ghost. If the association is ambiguous, verify normal placement for the original root and continued taskbar feedback.
- **Background run:** move, resize, maximize and minimize the app during the run; a second monitor with another DPI; another app's window partly over the app.
- **Floating windows:** the app's floating palettes stay above the frame; the Caddis panel floating; Rhino's floating viewports and AutoCAD's floating drawing windows.
- **Revit targets and waiting.** Check single and tiled views against their API rectangles with the Project Browser and Properties visible. Open Options and submit an evaluation in UI-thread mode. The label shows the waiting hint until the dialog closes and the run starts.
- **AutoCAD commands:** `caddis_command` with a command that waits for input, until it is cancelled.
- **Exports:** an export in each app.
- **Captures:** `caddis_capture_viewport` during a background run shows no frame.
- **Taskbar.** Minimize during a run, then let it finish while minimized. Check progress and the badge during the run, the badge alone during the linger and a clear button afterwards. Repeat with a run started while already minimized.
- **Desktops:** a virtual desktop switch during a run.
- **Exit:** exiting the app during a background run.
- **Rhino on Mac.** During a ten-second UI-thread evaluation, verify the border and run id are visible before Rhino becomes responsive again. Repeat with a long command and export. Verify cleanup after completion and the linger.

## Results, 2026-12-05

Screenshots composed of the app's window and the frame's windows, each with `PrintWindow`, so no other app is in them.
`PrintWindow` on a window whose UI thread is blocked waits for the run, so captures during a blocking run use the app's window from before the run.

| Test | Rhino 8 (.NET 8, .NET Framework) | Revit 2026.5 | AutoCAD 2025 |
|---|---|---|---|
| UI-thread run: frame and label count while the app is blocked | yes, with `Rhino waits for it` after about 5 s | yes, `Revit waits for it` | yes, `AutoCAD waits for it` |
| Frame around the drawing area only | `MDIClient` of the docked viewports | the view, also four tiled views each, label on the active one | the view, without file and layout tabs and the palette |
| Waiting run | not tried | `Caddis r8 waits for Revit: finish the command or close the dialog` while Options was open, then started and finished | not tried |
| Background run: move, resize, minimize, restore | frame follows within one poll of 300 ms, hides while minimized, comes back | | |
| Floating windows | a floating viewport gets a frame without label, Rhino's floating panel stays above the frame | | |
| Commands, exports | `Caddis running commands c10 · 3 s` | | `Caddis running commands c2 · 2 s`, cancelled at its prompt |
| Capture during a background run | no frame pixels | | no frame pixels |
| Taskbar | badge and progress during the run, badge during the linger, cleared after | | |
| Panel | session row with the label on yellow, Avalonia 11 on .NET Framework | session row with the label on yellow, Avalonia 12 | |
| Exit during a background run | exits in 3 s | Revit 2026.5 hangs on exit also with the released Caddis and without runs | not tried: AutoCAD 2025 hangs on exit |

## Open questions

1. **AutoCAD status bar:** not decided yet. A pane through the public `Application.StatusBar.Panes` is possible, but AutoCAD's UI thread draws it, so during a UI-thread run it freezes like the panel. It adds little to the frame and the taskbar. A permanent pane such as "Caddis on 7830" that opens the panel would show the server's state rather than the runs. Suggestion: decide after the frame is in use.
2. **Linger:** is 1.5 s right?
3. **Setting:** a setting to turn the indicator off? Suggestion: yes, on by default. Implemented so, 2026-12-05.
4. **Rhino's floating viewports:** frame them too? Suggestion: yes, without a label. Implemented so, 2026-12-05.
5. **Clickable label:** clicking it could open the panel, or cancel a background run. The label window would then not be click-through. Suggestion: later.
6. **Waiting delay:** is showing the waiting state after 500 ms right?
7. **Mac badge:** a Dock badge for Rhino on Mac (`NSDockTile.badgeLabel`). Suggestion: later.

## Risks

- **Z-order:** if an event is missed, the frame can be hidden behind the app or above a window that covers it for up to 250 ms.
- **Ghost windows.** `GhostWindowFromHungWindow` is undocumented; a ghost was not seen in the tests.
- **Taskbar progress.** Host progress can overwrite Caddis progress on the same window, and Caddis cleanup can clear a host update.
- **Screen readers** see the frame windows. Give them names, e.g. "Caddis run indicator", and keep them disabled.
- **Viewports:** windows over a DirectX viewport may turn off independent flip while the frame shows. No visible effect is expected.
