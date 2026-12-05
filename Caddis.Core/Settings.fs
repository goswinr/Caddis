namespace Caddis

open System
open System.IO
open System.Text.Json.Nodes

/// On which thread F# scripts are evaluated.
type ThreadMode =
    /// On the host's UI thread. Safest for RhinoCommon, but a running script blocks the UI and can't be cancelled.
    | UiThread
    /// On a dedicated background thread. Scripts can be cancelled or timed out and the UI stays responsive.
    | Background

module ThreadMode =

    let toString (m: ThreadMode) =
        match m with
        | UiThread -> "ui"
        | Background -> "background"

    let tryParse (s: string) =
        match (if isNull s then "" else s.Trim().ToLowerInvariant()) with
        | "ui" | "uithread" | "sync" -> Some UiThread
        | "background" | "async" -> Some Background
        | _ -> None


type CaddisSettings = {
    /// The preferred port. If it is taken the next free one is used.
    port: int
    /// Start the server when the host app starts.
    autoStart: bool
    /// The thread mode a new session starts in.
    threadMode: ThreadMode
    /// Echo script output to the host, e.g. the Rhino command line.
    echoOutput: bool
    /// Cancel host commands that a script starts, e.g. via RhinoApp.RunScript, when they wait for input, see inputTimeoutMs.
    cancelWaitingCommands: bool
    /// Maximum number of characters captured per output stream of a run.
    maxOutputChars: int
    /// Additional arguments for F# Interactive, e.g. "--define:DEBUG".
    extraFsiArgs: string[]
    /// Show a frame around the drawing area and a badge on the taskbar button while a run is in progress, see RunIndicator.
    showRunIndicator: bool
    }

module CaddisSettings =

    /// A command that waits this long for input is cancelled: always in command runs, in F# runs with cancelWaitingCommands.
    let inputTimeoutMs = 3000

    let defaults = {
        port = 7810
        autoStart = false
        threadMode = UiThread
        echoOutput = true
        cancelWaitingCommands = false
        maxOutputChars = 200_000
        extraFsiArgs = [||]
        showRunIndicator = true
        }

    let toJson (s: CaddisSettings) : JsonObject =
        Json.obj [
            "port", Json.ofInt s.port
            "autoStart", Json.ofBool s.autoStart
            "threadMode", Json.ofString (ThreadMode.toString s.threadMode)
            "echoOutput", Json.ofBool s.echoOutput
            "cancelWaitingCommands", Json.ofBool s.cancelWaitingCommands
            "maxOutputChars", Json.ofInt s.maxOutputChars
            "extraFsiArgs", Json.ofStrings s.extraFsiArgs
            "showRunIndicator", Json.ofBool s.showRunIndicator
        ]

    /// Missing or invalid values fall back to the given defaults.
    let ofJson (d: CaddisSettings) (n: JsonNode) : CaddisSettings =
        {
            port = Json.tryInt "port" n |> Option.filter (fun p -> p > 0 && p < 65536) |> Option.defaultValue d.port
            autoStart = Json.tryBool "autoStart" n |> Option.defaultValue d.autoStart
            threadMode = Json.tryString "threadMode" n |> Option.bind ThreadMode.tryParse |> Option.defaultValue d.threadMode
            echoOutput = Json.tryBool "echoOutput" n |> Option.defaultValue d.echoOutput
            cancelWaitingCommands = Json.tryBool "cancelWaitingCommands" n |> Option.defaultValue d.cancelWaitingCommands
            maxOutputChars = Json.tryInt "maxOutputChars" n |> Option.filter (fun c -> c > 0) |> Option.defaultValue d.maxOutputChars
            extraFsiArgs = Json.tryStringArray "extraFsiArgs" n |> Option.defaultValue d.extraFsiArgs
            showRunIndicator = Json.tryBool "showRunIndicator" n |> Option.defaultValue d.showRunIndicator
        }


/// Reads and writes the settings and the discovery files, all in one folder.
/// Each host app has its own settings file and defaults, e.g. its own port.
type SettingsStore(folder: string, settingsFileName: string, defaults: CaddisSettings) =

    let settingsPath = Path.Combine(folder, settingsFileName)
    let instancesFolder = Path.Combine(folder, "instances")

    /// %AppData%/Caddis on Windows, ~/.config/Caddis on Mac (.NET's ApplicationData folder).
    static member DefaultFolder =
        Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.ApplicationData, "Caddis")

    /// settings-rhino.json with the default settings, used by Rhino.
    new(folder: string) = SettingsStore(folder, "settings-rhino.json", CaddisSettings.defaults)

    new() = SettingsStore(SettingsStore.DefaultFolder, "settings-rhino.json", CaddisSettings.defaults)

    member _.Folder = folder

    member _.SettingsPath = settingsPath

    /// Contains one JSON file per running server, named by process id.
    member _.InstancesFolder = instancesFolder

    /// Loads the settings, or writes and returns the defaults if there is no settings file yet.
    /// If the file can't be parsed the defaults are returned and the file is left untouched.
    member this.Load() : CaddisSettings =
        try
            if File.Exists settingsPath then
                File.ReadAllText settingsPath |> Json.parse |> CaddisSettings.ofJson defaults
            else
                this.Save defaults
                defaults
        with _ ->
            defaults

    member _.Save(s: CaddisSettings) =
        Directory.CreateDirectory folder |> ignore
        File.WriteAllText(settingsPath, CaddisSettings.toJson s |> Json.toText)
