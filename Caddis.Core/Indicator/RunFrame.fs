namespace Caddis

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Runtime.InteropServices
open System.Threading

/// The colors of the run indicator: the frame, its label, the taskbar and the panel's session row use the same.
module RunIndicatorColors =

    /// Dark yellow, RGB 210, 160, 0: "caution, something else is acting here".
    let frame = (210uy, 160uy, 0uy)

    /// The text on the frame color, near-black.
    let text = (32uy, 32uy, 32uy)

    let frameHex = "#D2A000"

    let textHex = "#202020"


/// The window class and the window procedure of the frame's windows, shared by all RunFrames of the process.
module internal RunFrameClass =

    /// The class of the windows of the frame and its label.
    let name = "CaddisRunFrame"

    /// The class of the message-only window that receives the frame thread's notifications and timers.
    let messagesName = "CaddisRunFrameMessages"

    /// The handler of each window, called on the window's thread. None lets DefWindowProc handle the message.
    let handlers = ConcurrentDictionary<nativeint, uint32 -> nativeint -> nativeint -> nativeint option>()

    /// In a static field, so that the GC never collects the delegate that Windows calls.
    let wndProc =
        Win32.WndProc(fun hwnd msg wParam lParam ->
            let handled =
                match handlers.TryGetValue hwnd with
                | true, h -> (try h msg wParam lParam with _ -> None)
                | _ -> None
            match handled with
            | Some result -> result
            | None ->
                if msg = Win32.WM_DESTROY then handlers.TryRemove hwnd |> ignore
                Win32.DefWindowProcW(hwnd, msg, wParam, lParam))

    let instance = lazy (Win32.GetModuleHandleW null)

    /// Registers both classes once per process. A second registration fails, which is fine.
    let register =
        lazy
            (for n in [ name; messagesName ] do
                let mutable wc = Win32.WNDCLASSEX()
                wc.cbSize <- uint32 (Marshal.SizeOf(typeof<Win32.WNDCLASSEX>))
                wc.lpfnWndProc <- Marshal.GetFunctionPointerForDelegate wndProc
                wc.hInstance <- instance.Force()
                wc.lpszClassName <- n
                Win32.RegisterClassExW(&wc) |> ignore)


/// The windows of the frame around one target window: four bars, and the label on the first target.
type internal FrameWindows = {
    target: nativeint
    bars: nativeint[]
    /// The top-level window of the target, or its ghost while Windows shows one, see RunFrame.
    mutable root: nativeint
    }


/// Draws a dark yellow frame around the app's drawing area and sets its taskbar button while a run is in progress, see RunIndicator.
/// The windows are plain Win32 windows of a background thread of their own, never of the app's UI thread.
/// So the frame stays responsive and its time counts while a run blocks that thread, and it costs no redraw of the viewports.
/// The thread never sends a message to a window of the app: a busy UI thread would block it. It only reads the app's windows
/// with functions that send none, and moves its own windows. They are unowned top-level windows that don't take clicks or focus,
/// kept directly above the target's top-level window in the Z-order.
/// Windows only.
type internal RunFrame
    (
        appName: string,
        getState: unit -> RunIndicatorState,
        nextChange: unit -> DateTime option,
        mainWindow: unit -> nativeint,
        targets: unit -> nativeint list,
        createTaskbar: unit -> ITaskbarButton,
        onError: exn -> unit
    ) =

    /// Posted to the message window: something changed, update the frame.
    let WM_UPDATE = Win32.WM_APP
    /// Posted to the message window: hide everything and end the thread.
    let WM_STOP = Win32.WM_APP + 1u
    /// Checks the place of the target and its Z-order while the frame shows. A missed event costs at most this long.
    let tickTimer = 1un
    let tickMs = 250u
    /// When the state changes next, e.g. the label's time or the end of the linger.
    let deadlineTimer = 2un

    let mutable messageWindow = 0n
    let mutable posted = 0
    let mutable failed = false
    let mutable stopped = false

    let frames = Dictionary<nativeint, FrameWindows>()
    /// The label: its window, its target, and its text.
    let mutable label: (nativeint * nativeint) option = None
    let mutable labelText = ""
    let mutable labelDpi = 96
    /// All windows of this frame, to skip them in the Z-order.
    let own = HashSet<nativeint>()
    /// Where each of the frame's windows is, to move only what changed.
    let positions = Dictionary<nativeint, int * int * int * int>()

    let mutable hooks: nativeint list = []
    let mutable ticking = false

    let mutable taskbar: ITaskbarButton option = None
    /// The progress last shown on the taskbar button, and the window that has the badge.
    let mutable shownProgress = TaskbarProgress.NoProgress
    let mutable badgeWindow = 0n
    let mutable shownGeneration = 0L

    let brush = lazy (Win32.CreateSolidBrush(Win32.rgb RunIndicatorColors.frame))
    let fonts = Dictionary<int, nativeint>()

    /// Segoe UI 9 pt at the DPI.
    let fontFor (dpi: int) =
        match fonts.TryGetValue dpi with
        | true, f -> f
        | _ ->
            let height = -(int (Math.Round(9.0 * float dpi / 72.0)))
            let f = Win32.CreateFontW(height, 0, 0, 0, 600, 0u, 0u, 0u, 1u, 0u, 0u, 5u, 0u, "Segoe UI") // semibold, ClearType
            fonts[dpi] <- f
            f

    /// 4 px at 96 dpi.
    let thicknessFor (dpi: int) = max 1 (int (Math.Round(4.0 * float dpi / 96.0)))

    /// The size of the text in the font of the DPI.
    let measure (dpi: int) (text: string) =
        let hdc = Win32.GetDC 0n
        try
            let old = Win32.SelectObject(hdc, fontFor dpi)
            let mutable r = Win32.RECT()
            Win32.DrawTextW(hdc, text, -1, &r, Win32.DT_CALCRECT ||| Win32.DT_SINGLELINE ||| Win32.DT_NOPREFIX) |> ignore
            Win32.SelectObject(hdc, old) |> ignore
            r.Right - r.Left, r.Bottom - r.Top
        finally
            Win32.ReleaseDC(0n, hdc) |> ignore

    let paint (hwnd: nativeint) (text: string option) =
        let mutable ps = Win32.PAINTSTRUCT()
        let hdc = Win32.BeginPaint(hwnd, &ps)
        try
            let mutable r = Win32.RECT()
            Win32.GetClientRect(hwnd, &r) |> ignore
            Win32.FillRect(hdc, &r, brush.Force()) |> ignore
            match text with
            | Some t ->
                let mutable textRect = r
                textRect.Top <- thicknessFor labelDpi
                Win32.SetBkMode(hdc, Win32.TRANSPARENT) |> ignore
                Win32.SetTextColor(hdc, Win32.rgb RunIndicatorColors.text) |> ignore
                let old = Win32.SelectObject(hdc, fontFor labelDpi)
                let format = Win32.DT_CENTER ||| Win32.DT_VCENTER ||| Win32.DT_SINGLELINE ||| Win32.DT_NOPREFIX ||| Win32.DT_END_ELLIPSIS
                Win32.DrawTextW(hdc, t, -1, &textRect, format) |> ignore
                Win32.SelectObject(hdc, old) |> ignore
            | None -> ()
        finally
            Win32.EndPaint(hwnd, &ps) |> ignore

    /// Messages of the frame's windows: painted by this thread, never hit by clicks, never activated.
    let windowHandler (isLabel: bool) (hwnd: nativeint) (msg: uint32) (_: nativeint) (_: nativeint) : nativeint option =
        if msg = Win32.WM_PAINT then
            paint hwnd (if isLabel then Some labelText else None)
            Some 0n
        elif msg = Win32.WM_ERASEBKGND then Some 1n
        elif msg = Win32.WM_NCHITTEST then Some Win32.HTTRANSPARENT
        elif msg = Win32.WM_MOUSEACTIVATE then Some Win32.MA_NOACTIVATE
        else None

    /// A hidden, disabled, click-through popup that never takes the focus and is not in Alt+Tab or the taskbar.
    let createWindow (isLabel: bool) =
        let exStyle = Win32.WS_EX_LAYERED ||| Win32.WS_EX_TRANSPARENT ||| Win32.WS_EX_NOACTIVATE ||| Win32.WS_EX_TOOLWINDOW
        let hwnd =
            Win32.CreateWindowExW(
                exStyle, RunFrameClass.name, "Caddis run indicator", Win32.WS_POPUP ||| Win32.WS_DISABLED,
                0, 0, 0, 0, 0n, 0n, RunFrameClass.instance.Force(), 0n
            )
        if hwnd = 0n then failwith $"Creating a window of the run indicator failed, error {Marshal.GetLastWin32Error()}."
        Win32.SetLayeredWindowAttributes(hwnd, 0u, 255uy, Win32.LWA_ALPHA) |> ignore
        RunFrameClass.handlers[hwnd] <- windowHandler isLabel hwnd
        own.Add hwnd |> ignore
        hwnd

    let destroyWindow (hwnd: nativeint) =
        own.Remove hwnd |> ignore
        positions.Remove hwnd |> ignore
        Win32.DestroyWindow hwnd |> ignore
        RunFrameClass.handlers.TryRemove hwnd |> ignore

    let destroyLabel () =
        match label with
        | Some(hwnd, _) ->
            destroyWindow hwnd
            label <- None
        | None -> ()

    let destroyFrame (target: nativeint) =
        match frames.TryGetValue target with
        | true, f ->
            for b in f.bars do
                destroyWindow b
            frames.Remove target |> ignore
            match label with
            | Some(_, t) when t = target -> destroyLabel ()
            | _ -> ()
        | _ -> ()

    // --- the taskbar button, which follows the run state, also while the frame is hidden ---

    let taskbarButton () =
        match taskbar with
        | Some t -> t
        | None ->
            let t = try createTaskbar () with _ -> TaskbarButton.Unavailable()
            taskbar <- Some t
            t

    /// Writes only changes: the host may use the progress of the same button, see the risks in the plan.
    let updateTaskbar (state: RunIndicatorState) =
        let window = try mainWindow () with _ -> 0n
        let progress =
            match state.phase with
            | IndicatorPhase.Waiting -> TaskbarProgress.Paused
            | IndicatorPhase.Running -> TaskbarProgress.Indeterminate
            | IndicatorPhase.Hidden
            | IndicatorPhase.Finished -> TaskbarProgress.NoProgress
        if window <> 0n && progress <> shownProgress then
            taskbarButton().SetProgress(window, progress)
            shownProgress <- progress
        match state.phase with
        | IndicatorPhase.Hidden ->
            if badgeWindow <> 0n then
                taskbarButton().SetBadge(badgeWindow, None)
                badgeWindow <- 0n
        | _ ->
            if window <> 0n && (badgeWindow <> window || shownGeneration <> state.generation) then
                if badgeWindow <> 0n && badgeWindow <> window then taskbarButton().SetBadge(badgeWindow, None)
                taskbarButton().SetBadge(window, Some state.label)
                badgeWindow <- window
                shownGeneration <- state.generation

    let clearTaskbar () =
        match taskbar with
        | Some t ->
            let window = try mainWindow () with _ -> 0n
            if window <> 0n && shownProgress <> TaskbarProgress.NoProgress then t.SetProgress(window, TaskbarProgress.NoProgress)
            shownProgress <- TaskbarProgress.NoProgress
            if badgeWindow <> 0n then t.SetBadge(badgeWindow, None)
            badgeWindow <- 0n
        | None -> ()

    // --- following the target ---

    let requestUpdate () =
        if messageWindow <> 0n && Interlocked.Exchange(&posted, 1) = 0 then
            Win32.PostMessageW(messageWindow, WM_UPDATE, 0n, 0n) |> ignore

    /// The windows whose moves move the frame: the targets and their top-level windows.
    let watched (hwnd: nativeint) =
        frames.ContainsKey hwnd || frames.Values |> Seq.exists (fun f -> f.root = hwnd || Win32.GetAncestor(f.target, Win32.GA_ROOT) = hwnd)

    /// Kept in a field, so that the GC doesn't collect the delegate while Windows calls it.
    let mutable hookProc: Win32.WinEventProc = null

    let onWinEvent (_: nativeint) (event: uint32) (hwnd: nativeint) (idObject: int) =
        if event = Win32.EVENT_OBJECT_LOCATIONCHANGE then
            if idObject = Win32.OBJID_WINDOW && hwnd <> 0n && watched hwnd then requestUpdate ()
        else
            // another window became the foreground one, e.g. the app's, which then covers the frame, or a window was minimized or restored
            requestUpdate ()

    let hook () =
        if hooks.IsEmpty then
            if isNull hookProc then
                hookProc <- Win32.WinEventProc(fun h e hwnd o _ _ _ -> try onWinEvent h e hwnd o with _ -> ())
            let pid = uint32 Environment.ProcessId
            let flags = Win32.WINEVENT_OUTOFCONTEXT
            hooks <-
                [
                    Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, 0n, hookProc, 0u, 0u, flags)
                    Win32.SetWinEventHook(Win32.EVENT_SYSTEM_MINIMIZESTART, Win32.EVENT_SYSTEM_MINIMIZEEND, 0n, hookProc, pid, 0u, flags)
                    Win32.SetWinEventHook(Win32.EVENT_OBJECT_LOCATIONCHANGE, Win32.EVENT_OBJECT_LOCATIONCHANGE, 0n, hookProc, pid, 0u, flags)
                ]
                |> List.filter ((<>) 0n)

    let unhook () =
        for h in hooks do
            Win32.UnhookWinEvent h |> ignore
        hooks <- []

    let setTicking (on: bool) =
        if on && not ticking then Win32.SetTimer(messageWindow, tickTimer, tickMs, 0n) |> ignore
        elif not on && ticking then Win32.KillTimer(messageWindow, tickTimer) |> ignore
        ticking <- on

    let hideAll () =
        for t in List.ofSeq frames.Keys do
            destroyFrame t
        destroyLabel ()
        unhook ()
        setTicking false

    /// The window directly above root in the Z-order that is not one of the frame's, to insert the frame below it.
    /// HWND_TOP if there is none, or only topmost windows.
    let insertAfter (root: nativeint) =
        let mutable w = Win32.GetWindow(root, Win32.GW_HWNDPREV)
        while w <> 0n && own.Contains w do
            w <- Win32.GetWindow(w, Win32.GW_HWNDPREV)
        if w = 0n || Win32.isTopmost w then Win32.HWND_TOP else w

    /// True if all the windows are above root, with no visible window of another kind between.
    let isPlaced (root: nativeint) (windows: nativeint list) =
        let remaining = HashSet<nativeint>(windows)
        let mutable w = Win32.GetWindow(root, Win32.GW_HWNDPREV)
        let mutable ok = true
        while ok && remaining.Count > 0 && w <> 0n do
            if not (remaining.Remove w) && not (own.Contains w) && Win32.IsWindowVisible w then ok <- false
            w <- Win32.GetWindow(w, Win32.GW_HWNDPREV)
        ok && remaining.Count = 0

    /// Moves and shows the windows of one top-level window, and puts them directly above it.
    let place (root: nativeint) (moves: (nativeint * (int * int * int * int)) list) (force: bool) =
        let moved =
            moves
            |> List.exists (fun (hwnd, pos) ->
                match positions.TryGetValue hwnd with
                | true, p -> p <> pos
                | _ -> true)
        if force || moved || not (isPlaced root (List.map fst moves)) then
            let after = insertAfter root
            let mutable info = Win32.BeginDeferWindowPos moves.Length
            for hwnd, (x, y, w, h) in moves do
                if info <> 0n then
                    info <- Win32.DeferWindowPos(info, hwnd, after, x, y, w, h, Win32.SWP_NOACTIVATE ||| Win32.SWP_SHOWWINDOW ||| Win32.SWP_NOOWNERZORDER)
            if info <> 0n then Win32.EndDeferWindowPos info |> ignore
            for hwnd, pos in moves do
                positions[hwnd] <- pos

    /// True if the windows of the frame were cloaked while the app's are not, e.g. after the app moved to another virtual desktop.
    let frameCloaked (f: FrameWindows) = Win32.isCloaked f.bars[0] && not (Win32.isCloaked f.root)

    /// The size of the label's text, for its text and DPI.
    let mutable labelSize: (string * int * (int * int)) option = None

    let labelSizeFor (dpi: int) (text: string) =
        match labelSize with
        | Some(t, d, size) when t = text && d = dpi -> size
        | _ ->
            let size = measure dpi text
            labelSize <- Some(text, dpi, size)
            size

    /// Where the windows of the frame of one target go, and the label if it has it.
    let layout (f: FrameWindows) (r: Win32.RECT) (withLabel: bool) (text: string) (moves: ResizeArray<nativeint * (int * int * int * int)>) =
        let dpi = Win32.dpiOf f.target
        let t = thicknessFor dpi
        let w, h = r.Right - r.Left, r.Bottom - r.Top
        moves.Add(f.bars[0], (r.Left, r.Top, w, t))
        moves.Add(f.bars[1], (r.Left, r.Bottom - t, w, t))
        moves.Add(f.bars[2], (r.Left, r.Top + t, t, h - 2 * t))
        moves.Add(f.bars[3], (r.Right - t, r.Top + t, t, h - 2 * t))
        // the label hangs from the middle of the top bar, like a tab
        if withLabel then
            let hwnd =
                match label with
                | Some(l, lt) when lt = f.target -> l
                | _ ->
                    destroyLabel ()
                    let l = createWindow true
                    label <- Some(l, f.target)
                    l
            if text <> labelText || dpi <> labelDpi then
                labelText <- text
                labelDpi <- dpi
                Win32.SetWindowTextW(hwnd, text) |> ignore // for screen readers; it is a window of this thread
                Win32.InvalidateRect(hwnd, 0n, false) |> ignore
            let tw, th = labelSizeFor dpi text
            let padX = int (Math.Round(8.0 * float dpi / 96.0))
            let padY = int (Math.Round(2.0 * float dpi / 96.0))
            let lw = max 1 (min (tw + 2 * padX) (w - 2 * t))
            let lh = t + th + 2 * padY
            moves.Add(hwnd, (r.Left + (w - lw) / 2, r.Top, lw, lh))

    let updateCore () =
        let state = getState ()
        updateTaskbar state
        match state.phase with
        | IndicatorPhase.Hidden -> hideAll ()
        | _ ->
            setTicking true
            hook ()
            let wanted =
                (try targets () with _ -> [])
                |> List.filter (fun t -> t <> 0n && Win32.IsWindow t)
                |> List.distinct
            for t in List.ofSeq frames.Keys do
                if not (List.contains t wanted) then destroyFrame t
            // a run that blocks the UI thread: the hint while Windows counts the app as not responding
            let onUi = state.kind <> FSharpCode || state.mode = UiThread
            let mutable hung = false
            let shown = ResizeArray<nativeint * nativeint * Win32.RECT>()
            for t in wanted do
                let root = Win32.GetAncestor(t, Win32.GA_ROOT)
                if onUi && root <> 0n && state.phase = IndicatorPhase.Running && Win32.IsHungAppWindow root then hung <- true
                // Windows shows a ghost window in place of a window that doesn't respond, once someone clicks it.
                // GhostWindowFromHungWindow names the ghost of exactly this window, which matching rectangles could not.
                let effective =
                    match (if root = 0n then None else Win32.ghostOf root) with
                    | Some g when Win32.IsWindowVisible g -> g
                    | _ -> root
                let rect = Win32.rectOf t
                let shows =
                    root <> 0n
                    && (effective <> root || Win32.IsWindowVisible t)
                    && Win32.IsWindowVisible effective
                    && not (Win32.IsIconic effective)
                    && not (Win32.isCloaked effective)
                    && (match rect with
                        | Some r -> r.Right - r.Left > 16 && r.Bottom - r.Top > 16
                        | None -> false)
                if shows then shown.Add((t, effective, rect.Value)) else destroyFrame t
            let text = if hung then state.label + RunIndicatorModel.hungSuffix appName else state.label
            let groups = Dictionary<nativeint, ResizeArray<nativeint * (int * int * int * int)>>()
            let rootChanged = HashSet<nativeint>()
            for i in 0 .. shown.Count - 1 do
                let target, root, r = shown[i]
                match frames.TryGetValue target with
                | true, f when frameCloaked f -> destroyFrame target
                | _ -> ()
                let f =
                    match frames.TryGetValue target with
                    | true, f -> f
                    | _ ->
                        let f = { target = target; bars = Array.init 4 (fun _ -> createWindow false); root = root }
                        frames[target] <- f
                        f
                if f.root <> root then
                    f.root <- root
                    rootChanged.Add root |> ignore
                let moves =
                    match groups.TryGetValue root with
                    | true, g -> g
                    | _ ->
                        let g = ResizeArray()
                        groups[root] <- g
                        g
                // the label goes on the first target that shows
                layout f r (i = 0) text moves
            if shown.Count = 0 then destroyLabel ()
            for KeyValue(root, moves) in groups do
                place root (List.ofSeq moves) (rootChanged.Contains root)

    let update () =
        if not failed && not stopped then
            try
                updateCore ()
            with e ->
                failed <- true
                (try hideAll () with _ -> ())
                (try clearTaskbar () with _ -> ())
                onError e
            // the next change of the state, e.g. 500 ms after a run was accepted, the next second of its time, or the end of the linger
            if not failed && not stopped then
                match (try nextChange () with _ -> None) with
                | Some at ->
                    let ms = (at - DateTime.UtcNow).TotalMilliseconds
                    let ms = uint32 (max 10.0 (min 3_600_000.0 (Math.Ceiling ms + 1.0)))
                    Win32.SetTimer(messageWindow, deadlineTimer, ms, 0n) |> ignore
                | None -> Win32.KillTimer(messageWindow, deadlineTimer) |> ignore

    let stop () =
        stopped <- true
        (try hideAll () with _ -> ())
        (try clearTaskbar () with _ -> ())
        for KeyValue(_, f) in fonts do
            Win32.DeleteObject f |> ignore
        fonts.Clear()
        if brush.IsValueCreated then Win32.DeleteObject(brush.Value) |> ignore
        Win32.DestroyWindow messageWindow |> ignore
        Win32.PostQuitMessage 0

    let messageHandler (msg: uint32) (wParam: nativeint) (_: nativeint) : nativeint option =
        if msg = WM_UPDATE then
            Interlocked.Exchange(&posted, 0) |> ignore
            update ()
            Some 0n
        elif msg = Win32.WM_TIMER && (unativeint wParam = tickTimer || unativeint wParam = deadlineTimer) then
            update ()
            Some 0n
        elif msg = WM_STOP then
            stop ()
            Some 0n
        else
            None

    let run () =
        try
            // so that GetWindowRect returns physical pixels whatever the DPI awareness of the app
            (try Win32.SetThreadDpiAwarenessContext Win32.PER_MONITOR_AWARE_V2 |> ignore with _ -> ())
            RunFrameClass.register.Force()
            let hwnd =
                Win32.CreateWindowExW(0u, RunFrameClass.messagesName, "Caddis run indicator", 0u, 0, 0, 0, 0, Win32.HWND_MESSAGE, 0n, RunFrameClass.instance.Force(), 0n)
            if hwnd = 0n then failwith $"Creating the message window of the run indicator failed, error {Marshal.GetLastWin32Error()}."
            RunFrameClass.handlers[hwnd] <- messageHandler
            messageWindow <- hwnd
            update ()
            let mutable msg = Win32.MSG()
            while Win32.GetMessageW(&msg, 0n, 0u, 0u) > 0 do
                Win32.TranslateMessage(&msg) |> ignore
                Win32.DispatchMessageW(&msg) |> ignore
        with e ->
            failed <- true
            onError e

    /// Started at the first run. A background thread: it never delays the exit of the app.
    let thread =
        lazy
            (let t = Thread(ThreadStart run, IsBackground = true, Name = "Caddis run frame")
             t.SetApartmentState ApartmentState.STA // for the taskbar's COM object
             t.Start()
             t)

    /// Updates the frame from the state, from any thread. Starts the frame's thread at the first call.
    member _.Notify() =
        thread.Force() |> ignore
        requestUpdate ()

    /// Hides the frame and the badge and ends the thread, e.g. in tests.
    member _.Stop() =
        if thread.IsValueCreated then
            let deadline = DateTime.UtcNow.AddSeconds 2.0
            while messageWindow = 0n && not failed && DateTime.UtcNow < deadline do
                Thread.Sleep 10
            if messageWindow <> 0n then Win32.PostMessageW(messageWindow, WM_STOP, 0n, 0n) |> ignore
            thread.Value.Join 2000 |> ignore
