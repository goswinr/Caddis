namespace Caddis

open System

/// The state machine of the run indicator, without side effects: which run it shows and how,
/// from the transitions that FsiHost publishes and the time. The clock is passed in, so tests control it.
module RunIndicatorModel =

    /// A run that has not started after this long is shown as waiting. Most runs start within milliseconds.
    let waitDelay = TimeSpan.FromMilliseconds 500.0

    /// How long a finished run stays shown. Most runs take less than 100 ms: without the linger they would flash for a single frame,
    /// and a series of runs would flicker.
    let linger = TimeSpan.FromSeconds 1.5

    type Model = {
        /// The latest phase of the newest run.
        latest: RunTransition option
        /// When the newest run was accepted.
        acceptedAt: DateTime
        /// When the newest run started.
        startedAt: DateTime option
        /// The run before the newest one, completed. It stays shown as finished while the newest one waits less than waitDelay,
        /// so that a series of runs doesn't flicker.
        previous: RunTransition option
        }

    let empty = { latest = None; acceptedAt = DateTime.MinValue; startedAt = None; previous = None }

    let private rank (p: RunPhase) =
        match p with
        | RunPhase.Accepted -> 0
        | RunPhase.Started -> 1
        | RunPhase.Completed -> 2

    /// Applies a transition. Only the newest generation counts, and within it phases only advance:
    /// a late completion of an older run, or a delayed start after the completion, changes nothing.
    let apply (t: RunTransition) (m: Model) : Model =
        match m.latest with
        | Some l when t.generation < l.generation -> m
        | Some l when t.generation = l.generation ->
            if rank t.phase <= rank l.phase then m
            else { m with latest = Some t; startedAt = (if t.phase = RunPhase.Started then Some t.at else m.startedAt) }
        | _ ->
            let previous =
                match m.latest with
                | Some l when l.phase = RunPhase.Completed -> Some l
                // its completion is not published yet, but the run is over: the new one took its slot
                | Some l -> Some { l with phase = RunPhase.Completed; at = t.at }
                | None -> None
            {
                latest = Some t
                acceptedAt = t.at
                startedAt = (if t.phase = RunPhase.Started then Some t.at else None)
                previous = previous
            }

    /// A time of a run that reads at a glance: "4 s", "2 min 5 s", "1 h 2 min".
    let time (t: TimeSpan) =
        let s = int t.TotalSeconds
        if s < 60 then $"{s} s"
        elif s < 3600 then $"{s / 60} min {s % 60} s"
        else $"{s / 3600} h {s % 3600 / 60} min"

    /// The text of the label and the panel's session row, e.g. "Caddis running r12 · 4 s".
    /// elapsed: how long the run has run, shown from 1 s on.
    let label (appName: string) (waitingHint: string option) (phase: IndicatorPhase) (t: RunTransition) (elapsed: TimeSpan) =
        match phase with
        | IndicatorPhase.Hidden -> ""
        | IndicatorPhase.Waiting ->
            let hint =
                match waitingHint with
                | Some h when not (String.IsNullOrWhiteSpace h) -> ": " + h
                | _ -> ""
            $"Caddis {t.runId} waits for {appName}{hint}"
        | IndicatorPhase.Running ->
            let what =
                match t.kind with
                | FSharpCode -> $"running {t.runId}"
                | HostCommands -> $"running commands {t.runId}"
                | HostExport -> $"exporting {t.runId}"
            let background = if t.kind = FSharpCode && t.mode = Background then " · background" else ""
            let time = if elapsed >= TimeSpan.FromSeconds 1.0 then " · " + time elapsed else ""
            $"Caddis {what}{background}{time}"
        | IndicatorPhase.Finished -> $"Caddis {t.runId} finished"

    /// Added to the label while Windows counts the app as not responding during a run on its UI thread.
    let hungSuffix (appName: string) = $" · {appName} waits for it"

    /// What the indicator shows at the time.
    let state (appName: string) (waitingHint: string option) (now: DateTime) (m: Model) : RunIndicatorState =
        let show (phase: IndicatorPhase) (t: RunTransition) (elapsed: TimeSpan) = {
            phase = phase
            generation = t.generation
            runId = t.runId
            kind = t.kind
            mode = t.mode
            label = label appName waitingHint phase t elapsed
        }
        match m.latest with
        | None -> RunIndicatorState.hidden
        | Some t ->
            match t.phase with
            | RunPhase.Completed -> if now - t.at < linger then show IndicatorPhase.Finished t TimeSpan.Zero else RunIndicatorState.hidden
            | RunPhase.Started -> show IndicatorPhase.Running t (now - (m.startedAt |> Option.defaultValue t.at))
            | RunPhase.Accepted ->
                if now - m.acceptedAt >= waitDelay then
                    show IndicatorPhase.Waiting t (now - m.acceptedAt)
                else
                    match m.previous with
                    | Some p when now - p.at < linger -> show IndicatorPhase.Finished p TimeSpan.Zero
                    | _ -> RunIndicatorState.hidden

    /// When the state changes next without a new transition: when a run starts waiting, the next second of its time, the end of the linger.
    let nextChange (now: DateTime) (m: Model) : DateTime option =
        match m.latest with
        | None -> None
        | Some t ->
            match t.phase with
            | RunPhase.Completed ->
                let ends = t.at + linger
                if ends > now then Some ends else None
            | RunPhase.Started ->
                let started = m.startedAt |> Option.defaultValue t.at
                let seconds = Math.Floor((now - started).TotalSeconds) + 1.0
                Some(started + TimeSpan.FromSeconds(max 1.0 seconds))
            | RunPhase.Accepted ->
                let waits = m.acceptedAt + waitDelay
                if waits <= now then
                    None // the waiting label has no time
                else
                    match m.previous with
                    | Some p when p.at + linger > now && p.at + linger < waits -> Some(p.at + linger)
                    | _ -> Some waits
