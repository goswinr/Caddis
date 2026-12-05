namespace Caddis

open System
open System.Threading

/// Shows the person working in the app that Caddis runs code: on Windows a dark yellow frame with a label around the drawing area
/// and a badge on the taskbar button, see RunFrame; in Rhino on Mac the app's own border, see RunIndicatorSupport.CustomIndicator.
/// It follows the transitions of FsiHost.RunChanged, and gives the panel the same state and text.
/// Errors turn it off for the rest of the process, it never fails or delays a run.
type RunIndicator
    (
        appName: string,
        waitingHint: string option,
        support: RunIndicatorSupport,
        isEnabled: unit -> bool,
        logError: string -> unit,
        clock: unit -> DateTime,
        createTaskbar: unit -> ITaskbarButton
    ) =

    let sync = obj ()
    let mutable model = RunIndicatorModel.empty
    let mutable failed = false
    let changed = Event<unit>()

    let enabled () = not failed && (try isEnabled () with _ -> true)

    let state () =
        if enabled () then lock sync (fun () -> RunIndicatorModel.state appName waitingHint (clock ()) model)
        else RunIndicatorState.hidden

    let nextChange () =
        if enabled () then lock sync (fun () -> RunIndicatorModel.nextChange (clock ()) model)
        else None

    let fail (e: exn) =
        let first = lock sync (fun () -> not failed && (failed <- true; true))
        if first then
            try logError $"Caddis: the run indicator failed and is off until {appName} restarts. {e.GetType().Name}: {e.Message}"
            with _ -> ()

    let frame =
        match support with
        | Win32Frame(mainWindow, targets) when OperatingSystem.IsWindows() ->
            Some(RunFrame(appName, state, nextChange, mainWindow, targets, createTaskbar, fail))
        | _ -> None

    // --- an indicator that the app draws itself ---

    let custom =
        match support with
        | CustomIndicator f -> Some f
        | _ -> None

    /// The state last given to the custom indicator.
    let mutable delivered = RunIndicatorState.hidden

    let mutable timer: Timer option = None

    /// Gives the custom indicator the current state if it changed, on the calling thread, and sets the timer for the next change.
    let rec deliver () =
        match custom with
        | None -> ()
        | Some show ->
            let s = state ()
            let isNew =
                lock sync (fun () ->
                    if s = delivered then false
                    else
                        delivered <- s
                        true)
            if isNew then
                try show s with e -> fail e
            match nextChange () with
            | Some at ->
                let due = max TimeSpan.Zero (at - clock ()) + TimeSpan.FromMilliseconds 1.0
                lock sync (fun () ->
                    match timer with
                    | Some t -> t.Change(due, Timeout.InfiniteTimeSpan) |> ignore
                    | None -> timer <- Some(new Timer((fun _ -> try deliver () with _ -> ()), null, due, Timeout.InfiniteTimeSpan)))
            | None -> ()

    let update () =
        frame |> Option.iter (fun f -> f.Notify())
        deliver ()
        try changed.Trigger() with e -> logError $"Caddis: updating the panel for the run indicator failed: {e.Message}"

    /// With the real clock and taskbar.
    new(appName, waitingHint, support, isEnabled, logError) =
        new RunIndicator(appName, waitingHint, support, isEnabled, logError, (fun () -> DateTime.UtcNow), TaskbarButton.Create)

    /// Applies a transition of FsiHost.RunChanged, on the thread where it happened. A start on the UI thread reaches
    /// a custom indicator inline, before the run blocks that thread.
    member _.Apply(t: RunTransition) =
        if not failed then
            lock sync (fun () -> model <- RunIndicatorModel.apply t model)
            update ()

    /// Shows the state again, e.g. after the setting showRunIndicator changed.
    member _.Refresh() = update ()

    /// What the indicator shows now. Hidden while the setting showRunIndicator is off.
    member _.State: RunIndicatorState = state ()

    /// True if an error turned the indicator off.
    member _.Failed = failed

    /// Raised after each transition and refresh, on the thread of the transition. The panel reads State when it gets to it.
    /// The time of a running run changes without it.
    [<CLIEvent>]
    member _.Changed = changed.Publish

    interface IDisposable with
        /// Hides the frame and ends its thread, e.g. in tests. The indicator of an app lives as long as the app.
        member _.Dispose() =
            frame |> Option.iter (fun f -> f.Stop())
            lock sync (fun () -> timer |> Option.iter (fun t -> t.Dispose()))
