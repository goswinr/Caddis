module Caddis.Tests.RunIndicatorTests

open System
open System.Collections.Concurrent
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Threading
open Xunit
open Caddis
open Caddis.Tests.Helpers

// --- the state machine, with a fake clock ---

let t0 = DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc)
let ms (n: float) = TimeSpan.FromMilliseconds n
let sec (n: float) = TimeSpan.FromSeconds n

let transition generation id kind mode phase at = { generation = generation; runId = id; kind = kind; mode = mode; phase = phase; at = at }
let fsharp generation id phase at = transition generation id FSharpCode UiThread phase at

let modelOf (transitions: RunTransition list) =
    transitions |> List.fold (fun m t -> RunIndicatorModel.apply t m) RunIndicatorModel.empty

let revitHint = Some "finish the command or close the dialog"

let stateAt (now: DateTime) (transitions: RunTransition list) = RunIndicatorModel.state "Revit" revitHint now (modelOf transitions)

[<Fact>]
let ``a run that has not started shows as waiting after 500 ms, with the app's hint`` () =
    let ts = [ fsharp 1L "r1" RunPhase.Accepted t0 ]
    Assert.Equal(IndicatorPhase.Hidden, (stateAt (t0 + ms 499.0) ts).phase)
    let s = stateAt (t0 + ms 500.0) ts
    Assert.Equal(IndicatorPhase.Waiting, s.phase)
    Assert.Equal("Caddis r1 waits for Revit: finish the command or close the dialog", s.label)
    Assert.Equal("Caddis r1 waits for Rhino", (RunIndicatorModel.state "Rhino" None (t0 + sec 3.0) (modelOf ts)).label)

[<Fact>]
let ``a running run shows its time from 1 s on`` () =
    let ts = [ fsharp 4L "r12" RunPhase.Accepted t0; fsharp 4L "r12" RunPhase.Started (t0 + ms 10.0) ]
    let at (d: TimeSpan) = stateAt (t0 + d) ts
    Assert.Equal(IndicatorPhase.Running, (at (ms 20.0)).phase)
    Assert.Equal("Caddis running r12", (at (ms 900.0)).label)
    Assert.Equal("Caddis running r12 · 4 s", (at (ms 4500.0)).label)
    Assert.Equal("Caddis running r12 · 1 min 5 s", (at (sec 65.2)).label)
    Assert.Equal("Caddis running r12 · 1 h 2 min", (at (sec 3725.0)).label)
    Assert.Equal(4L, (at (ms 20.0)).generation)
    Assert.Equal("r12", (at (ms 20.0)).runId)

[<Fact>]
let ``labels of background runs, commands and exports`` () =
    let started kind mode id = [ transition 1L id kind mode RunPhase.Started t0 ]
    Assert.Equal("Caddis running r3 · background · 2 s", (stateAt (t0 + sec 2.0) (started FSharpCode Background "r3")).label)
    Assert.Equal("Caddis running commands c13 · 2 s", (stateAt (t0 + sec 2.0) (started HostCommands UiThread "c13")).label)
    Assert.Equal("Caddis exporting x14", (stateAt (t0 + ms 300.0) (started HostExport UiThread "x14")).label)
    Assert.Equal(" · Revit waits for it", RunIndicatorModel.hungSuffix "Revit")

[<Fact>]
let ``a finished run lingers for 1.5 s`` () =
    let ts = [ fsharp 1L "r1" RunPhase.Accepted t0; fsharp 1L "r1" RunPhase.Started t0; fsharp 1L "r1" RunPhase.Completed (t0 + ms 50.0) ]
    let s = stateAt (t0 + ms 1549.0) ts
    Assert.Equal(IndicatorPhase.Finished, s.phase)
    Assert.Equal("Caddis r1 finished", s.label)
    Assert.Equal(RunIndicatorState.hidden, stateAt (t0 + ms 1550.0) ts)

[<Fact>]
let ``a new run replaces a finished one when it starts, without hiding in between`` () =
    let a = [ fsharp 1L "r1" RunPhase.Accepted t0; fsharp 1L "r1" RunPhase.Started t0; fsharp 1L "r1" RunPhase.Completed (t0 + ms 50.0) ]
    let b = a @ [ fsharp 2L "r2" RunPhase.Accepted (t0 + ms 1000.0) ]
    // r2 waits less than 500 ms: r1 stays shown as finished, the frame doesn't blink
    Assert.Equal("Caddis r1 finished", (stateAt (t0 + ms 1100.0) b).label)
    let started = b @ [ fsharp 2L "r2" RunPhase.Started (t0 + ms 1100.0) ]
    let s = stateAt (t0 + ms 1100.0) started
    Assert.Equal(IndicatorPhase.Running, s.phase)
    Assert.Equal("r2", s.runId)
    // waiting longer: r2 shows as waiting, also during r1's linger
    Assert.Equal("Caddis r2 waits for Revit: finish the command or close the dialog", (stateAt (t0 + ms 1500.0) b).label)
    // after r1's linger and before r2 waits 500 ms: nothing
    let late = a @ [ fsharp 2L "r2" RunPhase.Accepted (t0 + ms 1400.0) ]
    Assert.Equal(IndicatorPhase.Hidden, (stateAt (t0 + ms 1700.0) late).phase)

[<Fact>]
let ``the next change is when a run starts waiting, at the next second of its time, and at the end of the linger`` () =
    let accepted = [ fsharp 1L "r1" RunPhase.Accepted t0 ]
    Assert.Equal(Some(t0 + ms 500.0), RunIndicatorModel.nextChange (t0 + ms 100.0) (modelOf accepted))
    Assert.Equal(None, RunIndicatorModel.nextChange (t0 + ms 600.0) (modelOf accepted))
    let started = accepted @ [ fsharp 1L "r1" RunPhase.Started (t0 + ms 10.0) ]
    Assert.Equal(Some(t0 + ms 1010.0), RunIndicatorModel.nextChange (t0 + ms 20.0) (modelOf started))
    Assert.Equal(Some(t0 + ms 4010.0), RunIndicatorModel.nextChange (t0 + ms 3500.0) (modelOf started))
    let completed = started @ [ fsharp 1L "r1" RunPhase.Completed (t0 + ms 3600.0) ]
    Assert.Equal(Some(t0 + ms 5100.0), RunIndicatorModel.nextChange (t0 + ms 3700.0) (modelOf completed))
    Assert.Equal(None, RunIndicatorModel.nextChange (t0 + ms 5100.0) (modelOf completed))

[<Fact>]
let ``a late completion of an older run leaves the newer run running`` () =
    let ts = [
        fsharp 1L "r1" RunPhase.Accepted t0
        fsharp 1L "r1" RunPhase.Started t0
        // FsiHost frees the slot before it completes r1, so r2 can start before r1's completion is published
        fsharp 2L "r2" RunPhase.Accepted (t0 + ms 100.0)
        fsharp 2L "r2" RunPhase.Started (t0 + ms 110.0)
        fsharp 1L "r1" RunPhase.Completed (t0 + ms 120.0)
        fsharp 1L "r1" RunPhase.Started (t0 + ms 130.0)
    ]
    let s = stateAt (t0 + ms 2200.0) ts
    Assert.Equal(IndicatorPhase.Running, s.phase)
    Assert.Equal("Caddis running r2 · 2 s", s.label)
    Assert.Equal(Some(t0 + ms 3110.0), RunIndicatorModel.nextChange (t0 + ms 2200.0) (modelOf ts))

[<Fact>]
let ``a delayed start after the completion of the same run changes nothing`` () =
    let ts = [ fsharp 1L "r1" RunPhase.Accepted t0; fsharp 1L "r1" RunPhase.Completed (t0 + ms 10.0); fsharp 1L "r1" RunPhase.Started (t0 + ms 20.0) ]
    Assert.Equal(IndicatorPhase.Finished, (stateAt (t0 + ms 30.0) ts).phase)
    Assert.Equal(IndicatorPhase.Hidden, (stateAt (t0 + sec 2.0) ts).phase)

[<Fact>]
let ``the indicator is hidden while the setting is off`` () =
    let mutable on = false
    use indicator = new RunIndicator("Rhino", None, NoIndicator, (fun () -> on), ignore)
    indicator.Apply(fsharp 1L "r1" RunPhase.Started DateTime.UtcNow)
    Assert.Equal(IndicatorPhase.Hidden, indicator.State.phase)
    on <- true
    Assert.Equal(IndicatorPhase.Running, indicator.State.phase)

// --- the transitions FsiHost publishes ---

/// The transitions of the service's runs, collected from FsiHost.RunChanged.
let collect (svc: CaddisService) =
    let events = ConcurrentQueue<RunTransition>()
    svc.Fsi.RunChanged.Add events.Enqueue
    events

let phasesOf (events: ConcurrentQueue<RunTransition>) (runId: string) =
    events |> Seq.filter (fun t -> t.runId = runId) |> Seq.map _.phase |> List.ofSeq

let waitFor (timeoutMs: int) (condition: unit -> bool) = SpinWait.SpinUntil(Func<bool> condition, timeoutMs)

[<Fact>]
let ``FsiHost publishes the accepted, started and completed run, with a new generation for each run`` () =
    let svc = newService ()
    let events = collect svc
    let r1 = eval svc "1"
    let r2 = eval svc "2"
    // the completion is published right after the outcome is set, on the thread that set it
    Assert.True(waitFor 5000 (fun () -> phasesOf events r2.Id |> List.contains RunPhase.Completed))
    Assert.Equal<RunPhase list>([ RunPhase.Accepted; RunPhase.Started; RunPhase.Completed ], phasesOf events r1.Id)
    Assert.Equal<RunPhase list>([ RunPhase.Accepted; RunPhase.Started; RunPhase.Completed ], phasesOf events r2.Id)
    let gen (r: Run) = events |> Seq.find (fun t -> t.runId = r.Id) |> _.generation
    Assert.Equal(gen r1 + 1L, gen r2)
    Assert.Equal(r2.Generation, gen r2)
    let s = svc.Indicator.State
    Assert.Equal(IndicatorPhase.Finished, s.phase)
    Assert.Equal($"Caddis {r2.Id} finished", s.label)

[<Fact>]
let ``command runs and exports publish their transitions`` () =
    let host = CommandTests.syncHost (fun _ -> RunOutcome.ofStatus Succeeded)
    let svc = CommandTests.newServiceWith host
    let events = collect svc
    let run = svc.StartCommands { commands = [| "_Line" |]; select = None; inputTimeoutMs = None; waitMs = None }
    Assert.True(run.Completion.Wait 5000)
    Assert.True(waitFor 5000 (fun () -> phasesOf events run.Id |> List.contains RunPhase.Completed))
    Assert.Equal<RunPhase list>([ RunPhase.Accepted; RunPhase.Started; RunPhase.Completed ], phasesOf events run.Id)
    Assert.Equal(HostCommands, (events |> Seq.find (fun t -> t.runId = run.Id)).kind)

[<Fact>]
let ``an abandoned run publishes its completion once, also when its thread finishes later`` () =
    let svc = newService ()
    svc.SetMode(Background).Wait()
    let events = collect svc
    let name = "CaddisTestRelease" + Guid.NewGuid().ToString "N"
    use release = new EventWaitHandle(false, EventResetMode.ManualReset, name)
    let waiting = Path.Combine(newTempDir (), "waiting.txt")
    // Cancellation can't stop a thread in native code: the run is abandoned after 5 s and its thread ends once released.
    let code =
        String.concat "\n" [
            "[<System.Runtime.InteropServices.DllImport(\"kernel32.dll\")>]"
            "extern uint32 WaitForSingleObject(nativeint handle, uint32 ms)"
            $"let release = System.Threading.EventWaitHandle.OpenExisting \"{name}\""
            $"System.IO.File.WriteAllText(@\"{waiting}\", \"\")"
            "WaitForSingleObject(release.SafeWaitHandle.DangerousGetHandle(), 0xFFFFFFFFu)"
        ]
    let run = svc.StartEval(evalArgs code).Result
    try
        Assert.True(phasesOf events run.Id |> List.contains RunPhase.Accepted)
        // a cancellation while FSI compiles the code would end the run at once
        Assert.True(waitFor 20000 (fun () -> File.Exists waiting), "The run did not start waiting.")
        Assert.Equal<RunPhase list>([ RunPhase.Accepted; RunPhase.Started ], phasesOf events run.Id)
        svc.Fsi.Cancel None |> ignore
        Assert.True(run.Completion.Wait 15000, "The run was not abandoned.")
        Assert.Contains("abandoned", run.Outcome.message |> Option.defaultValue "")
        release.Set() |> ignore
        Thread.Sleep 1000 // the old thread ends and calls finishRun, whose Complete returns false
        Assert.Equal(1, phasesOf events run.Id |> List.filter ((=) RunPhase.Completed) |> List.length)
    finally
        release.Set() |> ignore

// --- the frame and the taskbar button, Windows only ---

module Native =

    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type RECT =
        val mutable Left: int
        val mutable Top: int
        val mutable Right: int
        val mutable Bottom: int

    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type MSG =
        val mutable hwnd: nativeint
        val mutable message: uint32
        val mutable wParam: nativeint
        val mutable lParam: nativeint
        val mutable time: uint32
        val mutable ptX: int
        val mutable ptY: int
        val mutable lPrivate: uint32

    [<UnmanagedFunctionPointer(CallingConvention.Winapi)>]
    type EnumProc = delegate of nativeint * nativeint -> bool

    [<DllImport("user32.dll", CharSet = CharSet.Unicode)>]
    extern nativeint CreateWindowExW(uint32 exStyle, string className, string name, uint32 style, int x, int y, int w, int h, nativeint parent, nativeint menu, nativeint inst, nativeint param)

    [<DllImport("user32.dll")>]
    extern int GetMessageW(MSG& msg, nativeint hwnd, uint32 min, uint32 max)

    [<DllImport("user32.dll")>]
    extern bool TranslateMessage(MSG& msg)

    [<DllImport("user32.dll")>]
    extern nativeint DispatchMessageW(MSG& msg)

    [<DllImport("user32.dll")>]
    extern bool PostMessageW(nativeint hwnd, uint32 msg, nativeint w, nativeint l)

    [<DllImport("user32.dll")>]
    extern bool PostThreadMessageW(uint32 thread, uint32 msg, nativeint w, nativeint l)

    [<DllImport("kernel32.dll")>]
    extern uint32 GetCurrentThreadId()

    [<DllImport("user32.dll")>]
    extern bool ShowWindow(nativeint hwnd, int cmd)

    [<DllImport("user32.dll")>]
    extern bool SetWindowPos(nativeint hwnd, nativeint after, int x, int y, int w, int h, uint32 flags)

    [<DllImport("user32.dll")>]
    extern bool GetWindowRect(nativeint hwnd, RECT& rect)

    [<DllImport("user32.dll")>]
    extern bool IsWindowVisible(nativeint hwnd)

    [<DllImport("user32.dll")>]
    extern bool IsWindow(nativeint hwnd)

    [<DllImport("user32.dll")>]
    extern bool EnumWindows(EnumProc proc, nativeint param)

    [<DllImport("user32.dll", CharSet = CharSet.Unicode)>]
    extern int GetClassNameW(nativeint hwnd, StringBuilder name, int max)

    [<DllImport("user32.dll")>]
    extern uint32 GetWindowThreadProcessId(nativeint hwnd, uint32& pid)

    [<DllImport("user32.dll")>]
    extern nativeint SetThreadDpiAwarenessContext(nativeint context)

    [<DllImport("user32.dll")>]
    extern uint32 GetDpiForWindow(nativeint hwnd)

    [<DllImport("user32.dll")>]
    extern bool DestroyIcon(nativeint icon)

    let rectOf (hwnd: nativeint) =
        let mutable r = RECT()
        GetWindowRect(hwnd, &r) |> ignore
        r.Left, r.Top, r.Right, r.Bottom

/// A top-level window on a thread of its own, as the target of the frame. It never takes the focus.
type TestWindow(x: int, y: int, w: int, h: int) =
    let ready = new ManualResetEventSlim(false)
    let mutable hwnd = 0n
    let mutable threadId = 0u
    let thread =
        Thread(
            (fun () ->
                Native.SetThreadDpiAwarenessContext -4n |> ignore // per monitor v2, like the frame's thread
                threadId <- Native.GetCurrentThreadId()
                // WS_OVERLAPPEDWINDOW, WS_EX_NOACTIVATE
                hwnd <- Native.CreateWindowExW(0x08000000u, "Static", "Caddis test target", 0x00CF0000u, x, y, w, h, 0n, 0n, 0n, 0n)
                Native.ShowWindow(hwnd, 4) |> ignore // SW_SHOWNOACTIVATE
                ready.Set()
                let mutable msg = Native.MSG()
                while Native.GetMessageW(&msg, 0n, 0u, 0u) > 0 do
                    Native.TranslateMessage(&msg) |> ignore
                    Native.DispatchMessageW(&msg) |> ignore),
            IsBackground = true
        )
    do
        thread.Start()
        ready.Wait 5000 |> ignore

    member _.Handle = hwnd
    member _.Move(x: int, y: int, w: int, h: int) = Native.SetWindowPos(hwnd, 0n, x, y, w, h, 0x0014u) |> ignore // SWP_NOZORDER, SWP_NOACTIVATE
    member _.Minimize() = Native.ShowWindow(hwnd, 7) |> ignore // SW_SHOWMINNOACTIVE
    member _.Restore() = Native.ShowWindow(hwnd, 4) |> ignore // SW_SHOWNOACTIVATE
    /// Destroys the window on its thread and ends the thread.
    member _.Destroy() =
        Native.PostMessageW(hwnd, 0x0010u, 0n, 0n) |> ignore // WM_CLOSE
        SpinWait.SpinUntil((fun () -> not (Native.IsWindow hwnd)), 5000) |> ignore
        Native.PostThreadMessageW(threadId, 0x0012u, 0n, 0n) |> ignore // WM_QUIT

    interface IDisposable with
        member this.Dispose() = if Native.IsWindow hwnd then this.Destroy()

/// The visible windows of the frame in this process, with their rectangles.
let frameWindows () =
    let found = ResizeArray<nativeint * (int * int * int * int)>()
    let pid = uint32 Environment.ProcessId
    let proc =
        Native.EnumProc(fun h _ ->
            let sb = StringBuilder 64
            Native.GetClassNameW(h, sb, sb.Capacity) |> ignore
            let mutable owner = 0u
            Native.GetWindowThreadProcessId(h, &owner) |> ignore
            if sb.ToString() = "CaddisRunFrame" && owner = pid && Native.IsWindowVisible h then found.Add(h, Native.rectOf h)
            true)
    Native.EnumWindows(proc, 0n) |> ignore
    GC.KeepAlive proc
    List.ofSeq found

/// Records the calls to the taskbar button.
type RecordingTaskbar() =
    let calls = ConcurrentQueue<string>()
    member _.Calls = List.ofSeq calls
    interface ITaskbarButton with
        member _.SetProgress(_, p) = calls.Enqueue $"progress {p}"
        member _.SetBadge(_, d) = calls.Enqueue(if d.IsSome then "badge on" else "badge off")

/// Runs a test of the frame with the thread in per-monitor DPI awareness, as the frame's thread, so the rectangles compare.
let onWindows (test: unit -> unit) =
    if OperatingSystem.IsWindows() then
        let previous = Native.SetThreadDpiAwarenessContext -4n
        try test () finally Native.SetThreadDpiAwarenessContext previous |> ignore

let frameOf (target: TestWindow) (taskbar: unit -> ITaskbarButton) (errors: ConcurrentQueue<string>) =
    new RunIndicator("Test", None, Win32Frame((fun () -> target.Handle), (fun () -> [ target.Handle ])), (fun () -> true), errors.Enqueue,
                     (fun () -> DateTime.UtcNow), taskbar)

let started (generation: int64) = fsharp generation $"r{generation}" RunPhase.Started DateTime.UtcNow
let accepted (generation: int64) = fsharp generation $"r{generation}" RunPhase.Accepted DateTime.UtcNow
let completed (generation: int64) = fsharp generation $"r{generation}" RunPhase.Completed DateTime.UtcNow

/// The four bars and the label, at the target's rectangle and DPI.
let assertFrames (target: TestWindow) =
    let l, t, r, b = Native.rectOf target.Handle
    let thickness = int (Math.Round(4.0 * float (Native.GetDpiForWindow target.Handle) / 96.0))
    let windows = frameWindows () |> List.map snd
    Assert.Equal(5, windows.Length)
    Assert.Contains((l, t, r, t + thickness), windows)
    Assert.Contains((l, b - thickness, r, b), windows)
    Assert.Contains((l, t + thickness, l + thickness, b - thickness), windows)
    Assert.Contains((r - thickness, t + thickness, r, b - thickness), windows)
    // the label hangs from the middle of the top bar
    let label = windows |> List.find (fun (_, lt, _, lb) -> lt = t && lb - lt > thickness)
    let ll, _, lr, _ = label
    Assert.True(abs ((ll + lr) - (l + r)) <= 1, $"The label {label} is not in the middle of {(l, r)}.")

let framesShow (expected: bool) (timeoutMs: int) = waitFor timeoutMs (fun () -> (frameWindows().Length > 0) = expected)

[<Fact>]
let ``the frame surrounds the target at its DPI and follows a move and a resize`` () =
    onWindows (fun () ->
        use target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        use indicator = frameOf target TaskbarButton.Unavailable errors
        indicator.Apply(accepted 1L)
        indicator.Apply(started 1L)
        Assert.True(framesShow true 2000, "The frame did not show.")
        assertFrames target
        target.Move(200, 180, 500, 360)
        // a location change event moves it at once, the safety timer within 250 ms
        Assert.True(waitFor 300 (fun () -> try assertFrames target; true with _ -> false), "The frame did not follow the target within 300 ms.")
        Assert.Empty errors)

[<Fact>]
let ``the frame hides while the target is minimized and comes back when it is restored`` () =
    onWindows (fun () ->
        use target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        use indicator = frameOf target TaskbarButton.Unavailable errors
        indicator.Apply(started 1L)
        Assert.True(framesShow true 2000)
        target.Minimize()
        Assert.True(framesShow false 1000, "The frame did not hide.")
        target.Restore()
        Assert.True(framesShow true 1000, "The frame did not come back.")
        assertFrames target
        Assert.Empty errors)

[<Fact>]
let ``the frame is gone after the linger`` () =
    onWindows (fun () ->
        use target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        use indicator = frameOf target TaskbarButton.Unavailable errors
        indicator.Apply(started 1L)
        Assert.True(framesShow true 2000)
        indicator.Apply(completed 1L)
        Thread.Sleep 1000
        Assert.Equal(5, frameWindows().Length)
        Assert.Equal("Caddis r1 finished", indicator.State.label)
        Assert.True(framesShow false 1500, "The frame stayed after the linger.")
        Assert.Equal(IndicatorPhase.Hidden, indicator.State.phase)
        Assert.Empty errors)

[<Fact>]
let ``a destroyed target hides the frame without an error`` () =
    onWindows (fun () ->
        let target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        use indicator = frameOf target TaskbarButton.Unavailable errors
        indicator.Apply(started 1L)
        Assert.True(framesShow true 2000)
        target.Destroy()
        Assert.True(framesShow false 1000, "The frame stayed after its target was destroyed.")
        Thread.Sleep 300
        Assert.Empty errors
        Assert.False indicator.Failed)

[<Fact>]
let ``the taskbar button shows the run also while the app is minimized`` () =
    onWindows (fun () ->
        use target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        let taskbar = RecordingTaskbar()
        use indicator = frameOf target (fun () -> taskbar) errors
        indicator.Apply(accepted 1L)
        indicator.Apply(started 1L)
        Assert.True(waitFor 2000 (fun () -> taskbar.Calls = [ "progress Indeterminate"; "badge on" ]), $"{taskbar.Calls}")
        target.Minimize()
        Assert.True(framesShow false 1000)
        // finishes while minimized: no progress, the badge stays during the linger, then it is cleared once
        indicator.Apply(completed 1L)
        Assert.True(waitFor 1000 (fun () -> taskbar.Calls.Length = 3))
        Assert.Equal("progress NoProgress", taskbar.Calls[2])
        Assert.True(waitFor 2500 (fun () -> taskbar.Calls.Length = 4))
        Assert.Equal("badge off", taskbar.Calls[3])
        // a run that starts while minimized: the taskbar shows it, the frame comes when the window is restored
        indicator.Apply(accepted 2L)
        indicator.Apply(started 2L)
        Assert.True(waitFor 1000 (fun () -> taskbar.Calls.Length = 6))
        Assert.Equal<string list>([ "progress Indeterminate"; "badge on" ], taskbar.Calls[4..])
        Thread.Sleep 300
        Assert.Empty(frameWindows ())
        target.Restore()
        Assert.True(framesShow true 1000)
        Assert.Equal(6, taskbar.Calls.Length)
        Assert.Empty errors)

[<Fact>]
let ``a run that waits shows a paused bar on the taskbar`` () =
    onWindows (fun () ->
        use target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        let taskbar = RecordingTaskbar()
        use indicator = frameOf target (fun () -> taskbar) errors
        indicator.Apply(accepted 1L)
        Thread.Sleep 300
        Assert.Empty taskbar.Calls
        Assert.True(waitFor 1000 (fun () -> taskbar.Calls = [ "progress Paused"; "badge on" ]), $"{taskbar.Calls}")
        Assert.Equal("Caddis r1 waits for Test", indicator.State.label)
        Assert.True(framesShow true 500)
        Assert.Empty errors)

[<Fact>]
let ``without the shell's taskbar the frame still shows`` () =
    onWindows (fun () ->
        use target = new TestWindow(120, 140, 640, 420)
        let errors = ConcurrentQueue()
        use indicator = frameOf target (fun () -> failwith "no Explorer") errors
        indicator.Apply(started 1L)
        Assert.True(framesShow true 2000)
        let unavailable = TaskbarButton.Unavailable()
        unavailable.SetProgress(target.Handle, TaskbarProgress.Indeterminate)
        unavailable.SetBadge(target.Handle, Some "Caddis running r1")
        unavailable.SetBadge(target.Handle, None)
        Assert.Empty errors)

[<Fact>]
let ``each size of the badge loads from the embedded icon`` () =
    Assert.Equal<int list>([ 16; 20; 24; 32 ], BadgeIcon.images.Force() |> List.map fst |> List.sort)
    for size in [ 16; 20; 24; 32 ] do
        Assert.Equal(size, fst (BadgeIcon.select size))
    Assert.Equal(32, fst (BadgeIcon.select 40))
    if OperatingSystem.IsWindows() then
        for size in [ 16; 20; 24; 32 ] do
            let icon = BadgeIcon.create size
            Assert.NotEqual(0n, icon)
            Native.DestroyIcon icon |> ignore

[<Fact>]
let ``the headless host shows no frame`` () =
    let svc = newService ()
    assertOk (eval svc "1")
    Assert.True(waitFor 2000 (fun () -> svc.Indicator.State.phase = IndicatorPhase.Finished))
    if OperatingSystem.IsWindows() then Assert.Empty(frameWindows ())
