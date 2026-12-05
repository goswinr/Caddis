# Caddis for Rhino

Caddis for Rhino hosts a persistent F# Interactive session inside Rhino, controlled through HTTP and MCP.
AI agents like Claude Code, and your own scripts, run F# code and Rhino commands in the Rhino you are working in.
See the [main README](../README.md) for what Caddis does, connecting an agent, the MCP tools and the REST endpoints.

> Tested in Rhino 8.35 and 9.0 on Windows, I am looking for someone to test it on Mac.

## Installation

In Rhino, run the command `PackageManager`, search for `Caddis` on the `Online` tab and click `Install`.
With `Automatically update packages when Rhino starts` checked, Rhino updates Caddis when it starts.
Caddis is also on [food4rhino](https://www.food4rhino.com/en/app/caddis).

![Rhino's Package Manager: the Online tab, the search for caddis, the Install button and the option to update packages when Rhino starts](Docs/install.png)

It runs in Rhino 8.19 or later on Windows and Mac, and in Rhino 9.

Also install the [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) or newer, so that scripts can use NuGet packages via `#r "nuget: Name"`.
Caddis runs without it, the panel shows when it is missing.

<details>
<summary>Builds for each .NET, and Fesh.Rhino</summary>

Rhino 8 runs Caddis on .NET 8, Rhino 9 gets its own build for .NET 10.
On Windows, Caddis also runs in Rhino 8 on .NET Framework (see the Rhino command `SetDotNetRuntime`, or start Rhino with `/netfx`).
There the panel is drawn with Avalonia 11, since Avalonia 12 needs .NET 8.

F# Interactive downloads NuGet packages with the .NET SDK. In Rhino 8 the .NET SDK 8 is enough.

Caddis can be loaded together with [Fesh.Rhino](https://github.com/goswinr/Fesh.Rhino),
both use the same versions of FSharp.Core and FSharp.Compiler.Service.
Caddis doesn't start a run while Fesh.Rhino runs a script, and Fesh.Rhino 0.36.1 or later doesn't start a script while Caddis runs one.

</details>

To run a local build of Caddis, see [Development](#development).

## The Caddis command

Run the command `Caddis`. Its options:
- `Start` / `Stop` the HTTP server, by default on `http://127.0.0.1:7810`, or the next free port. On start it prints the commands to add Caddis to Claude Code and Codex.
- `Panel` opens the [Caddis panel](#the-caddis-panel).
- `Mode` runs scripts on the `UIThread` or in the `Background`. Changing it resets the F# session.
- `Cancel` the current run, `Reset` the F# session.
- `AutoStart` starts the server when Rhino starts.
- `EchoOutput` also writes the output of runs to the Rhino command line.
- `CancelWaitingCommands` (off by default) cancels Rhino commands that an F# script starts, e.g. via `RhinoApp.RunScript`,
  when they wait 3 s for input that the macro doesn't give.

It is scriptable, e.g. `-Caddis Start`.

<details>
<summary>More on the options and the settings file</summary>

`CancelWaitingCommands` is also a checkbox in the panel. When it cancels a command, the script goes on, and the result has a note with the prompt.
Without it such a command waits until someone gives the input in Rhino. In background mode only commands started via `Caddis.Script.OnUi` are watched,
so commands you type in Rhino while a script runs are never cancelled.

The settings are saved in `%AppData%\Caddis\settings-rhino.json` on Windows and `~/.config/Caddis/settings-rhino.json` on Mac.

</details>


## The Caddis panel

Open it with the command `Caddis` and the option `Panel`, then dock it like any Rhino panel.
It follows Rhino's light, dark or custom theme as soon as it changes. All its buttons and options have tooltips.

| Dark theme, during a run | Light theme, with the settings unfolded |
| --- | --- |
| ![The Caddis panel in Rhino's dark theme: run r5 is in progress on the background thread, with Cancel in place of Reset, and the code of run r3 is shown](Docs/panel-dark.png) | ![The Caddis panel in Rhino's light theme: the settings are unfolded with the agents first, and the output of run r3 is shown](Docs/panel-light.png) |

Both screenshots were taken in Rhino 8 with a local build after Caddis 0.3.10, during and after five short runs:
`r1` gets the document, `r2` adds a circle, `r3` adds five spheres and prints where they are, `c4` runs the command `_Zoom _All _Extents`,
and `r5` counts to ten on the background thread, one step a second.

<details>
<summary>What the panel shows</summary>

- Each button has an icon before its text. The buttons of the status, of the agents and of the runs each have one width and line up at the right, at any width of the panel.
- `Server` shows where the server listens, e.g. `127.0.0.1:7810`. A click on it copies the URL, a right-click also offers the URL that agents call. Its tooltip lists the latest request of each MCP client. `Start` / `Stop` the server.
- `F# session` shows its state and thread mode, or, while a run waits or runs, the label of the frame on its yellow, e.g. `Caddis running r12 · 4 s`. `Reset` starts a new F# session. While a run is in progress, `Cancel` takes its place and stops a run on the background thread.
- While the server runs, `Agents` shows the agents that are set up, a green dot for this Rhino, amber for another one,
  with how long ago their latest request came, see [Connect an AI agent](../README.md#4-connect-an-ai-agent).
  While none is set up for this Rhino, `Set up…` unfolds the settings.
- The `Settings` row shows the version of Caddis and unfolds the settings. First Claude Code, Codex and Claude Desktop, each with its state,
  and `Set up` or `Switch here` when there is something to do. Then the thread mode and the options `Start with Rhino`, `Echo output to the command line`,
  `Cancel commands in scripts that wait for input` and `Frame the drawing area while a run is in progress`, and the versions of .NET, FSharp.Core and FSharp.Compiler.Service, and whether this is the latest Caddis.
- When a newer Caddis is on Yak, a blue notice says so: update it in Rhino's `PackageManager`.
  Once it is installed, the notice says that Rhino loads it when it restarts. Caddis checks Yak when Rhino starts.
- Internal errors of Caddis show in an amber notice, with `Show` and `Clear`. Red is only for runs that failed.
- The recent runs are listed newest first, with an icon of their status, their id, first line of code, start time and duration:
  `r` for F# code, `c` for Rhino commands, `x` for exports. Green is ok, red a compile or runtime error, amber a timeout, gray cancelled.
  A run in progress shows `running ..` on yellow.
- Above the tabs, the selected run's status, duration, start time and thread, with `Run again` and `Export`.
- `Output` shows the value, stdout, the Rhino command line, F# Interactive's output, errors and files of the selected run,
  for a failed run the errors first. Errors are red, and Ctrl+F searches.
- `Code` shows its code read-only, with F# highlighting, line numbers and search (Ctrl+F).
  It is formatted with Fantomas, unchecking `Formatted` shows the code as it was run, whose line numbers match the errors.
  `Run again` runs the code of the selected F# run as a new run.
  `Export` saves the code of the run to an `.fsx` file, `Export all` above the runs saves all successful F# runs to one,
  oldest first, each after a comment with its id and time. Both save the code as it is shown, formatted or not.

</details>

<details>
<summary>Where the panel goes when Rhino starts, and how it is hosted</summary>

When Rhino closes, Caddis saves whether the panel is shown and where, in `panel-rhino8.json` or `panel-rhino9.json` in `%AppData%\Caddis`.
At the next start it moves the panel back if Rhino shows it elsewhere, e.g. after an update of Caddis:
docked, to the tabs of a panel it was docked with; floating, to its place on the screen, on Windows.

Its content is the Avalonia panel shared with Revit and AutoCAD in `Caddis.UI`, hosted in Rhino's Eto docking container.
Rhino supplies its theme colors and the additional command-line settings.

</details>

<details>
<summary>While a run is in progress</summary>

While Caddis runs F# code, Rhino commands or an export, a dark yellow frame surrounds the viewports,
with a label at the top such as `Caddis running r12 · 4 s`, so you can see when something other than you is working in Rhino:

- On the `UI thread` (the default) Rhino is blocked until the run ends. The frame tells you why, and its time keeps counting.
  Once Windows counts Rhino as not responding, the label adds `Rhino waits for it`.
- On a `Background thread` Rhino stays usable, and the frame warns you that a script may change the document while you work. The label says `background`.

![Rhino's viewports in a dark yellow frame, with the label "Caddis running r5 · 6 s · Rhino waits for it" at the middle of its top edge, during a run that blocks Rhino](Docs/run-frame.png)

The label says what the run does, and changes with it:

| When | Label |
|---|---|
| A run on the UI thread has started. Its time counts from 1 s on | ![Caddis running r5 · 1 s](Docs/run-label-running.png) |
| It still blocks Rhino after about 5 s, and Windows counts Rhino as not responding | ![Caddis running r5 · 6 s · Rhino waits for it](Docs/run-label-not-responding.png) |
| It has finished. The frame stays for 1.5 s, then it is gone | ![Caddis r5 finished](Docs/run-label-finished.png) |
| A run on the background thread | ![Caddis running r8 · background · 2 s](Docs/run-label-background.png) |
| Rhino commands of `caddis_command` | ![Caddis running commands c10 · 2 s](Docs/run-label-commands.png) |

Rhino's taskbar button during a run, in the 1.5 s after it, and afterwards:

![Rhino's taskbar button three times: with the Caddis badge and a moving bar, with the badge only, and plain](Docs/run-taskbar.png)

The panel's `F# session` row shows the label on the same yellow while the panel can repaint, that is during a run on the background thread:

![The Caddis panel's F# session row on yellow: Caddis running r2 · background · 3 s](Docs/run-panel.png)

A floating viewport gets a frame of its own. Rhino's taskbar button shows a Caddis badge during the run, also while Rhino is minimized.
A finished run stays shown for 1.5 s, so that short runs don't flash.
On Windows the frame is drawn by Caddis' own windows, not by Rhino, so Rhino doesn't redraw the viewports for it, and captures with `caddis_capture_viewport`, `RhinoView.CaptureToBitmap` or `ViewCaptureToFile`, and prints, don't include it.
On Mac Rhino draws a border with the label in every viewport instead; it can't count while a run blocks Rhino.

Turn it off with `Frame the drawing area while a run is in progress` in the panel's settings.
</details>

## Rhino commands

`caddis_command` (REST: `POST /command`) runs Rhino command macros, as typed at the command line or in a button macro, e.g. `["-_Line 0,0,0 10,0,0", "_Zoom _All _Extents"]`,
one after the other until one does not succeed. It always runs on the UI thread.
It returns the result of each command, the ids of the objects they created, changed and deleted, the selection if it changed,
and the text they printed to the command line, e.g. of `_What`, `_Length` or `_Area`.
A command that opens a dialog blocks Rhino until someone closes it, so use the scripted `-` version of a command.

Every run is wrapped in one Rhino undo record.
`caddis_capture_viewport` captures a viewport as PNG, `caddis_export` exports to any file format Rhino can write, except PDF.

<details>
<summary>More on commands: selection, input, undo and output</summary>

`select` selects objects by id before the first command. A command that waits for input that its macro doesn't give is cancelled
after `inputTimeoutMs` (default 3 s), the result shows its prompt; 0 waits for the person in Rhino, e.g. for `_Pause`.
A leading `!` is left out. Each command that changes the document is one undo step, `caddis_undo` undoes all of a call.

The results of F# runs also contain what was printed to the Rhino command line, e.g. by `RhinoApp.WriteLine` or by commands run via `RhinoApp.RunScript`.

</details>

## In scripts

RhinoCommon and System.Drawing.Common are referenced in every session.
Other assemblies of Rhino can be referenced by file name, e.g. `#r "Eto.dll"` or `#r "Rhino.UI.dll"`,
and NuGet packages via `#r "nuget: Name"`, which needs the .NET SDK 8 or newer, 10 in Rhino 9 (see [NuGet packages](../README.md#nuget-packages)).

In background mode, calls to RhinoCommon that touch the document or the UI go in `Caddis.Script.OnUi(fun () -> ...)`, as in the [exemplary run](#exemplary-run).
`RHINO` is defined for `#if`, and `NETFRAMEWORK` in Rhino on .NET Framework.

### Rhino.Scripting

[Rhino.Scripting](https://github.com/goswinr/Rhino.Scripting) has the 900+ functions of rhinoscriptsyntax for F#, named and used as in Python,
and [Rhino.Scripting.FSharp](https://github.com/goswinr/Rhino.Scripting.FSharp) adds curried versions for pipelines and extensions of RhinoCommon types.
When the .NET SDK is installed, so that NuGet packages can be used, the MCP instructions suggest them to the agent for common tasks,
e.g. adding objects, layers, names, colors and user text:

```fsharp
#r "nuget: Rhino.Scripting.FSharp"
open Rhino.Scripting
open Rhino.Scripting.FSharp
type rs = RhinoScriptSyntax

rs.AddPoint(1., 2., 3.) |>! rs.setLayer "Points"
```

Once the package is loaded, `caddis_describe` shows its functions with their docs, e.g. `RhinoScriptSyntax.ObjectLayer`.

<details>
<summary>How Caddis works with Rhino.Scripting and Fesh.Rhino</summary>

Rhino.Scripting looks for Rhino's UI thread in Fesh.Rhino. Caddis gives it the UI thread too, so that its functions that use the UI work in background mode without Fesh.Rhino.
It also clears Rhino.Scripting's Esc state before each run, as Fesh.Rhino does: an Esc pressed in Rhino before, e.g. to deselect objects, doesn't make `rs.EscapeTest()` raise.
With Fesh.Rhino loaded, `rs.Get*` functions hide the Fesh window, also in Caddis runs. With Fesh.Rhino 0.36.0 or older, `rs.Print` in Caddis runs also writes to Fesh's log.

</details>

## Exemplary run

An agent sent these, the panel lists them newest first:

- `r1` adds three twisted towers of 80 floor slabs, via `caddis_eval`:
  <details><summary>F# code</summary>

  ```fsharp
  open System
  open System.Drawing
  open Rhino.Geometry
  open Rhino.DocObjects

  // Three twisted towers: their floor slabs get smaller and turn a bit more with every floor.
  let floorHeight = 3600.0

  let tower (origin: Point3d) (floors: int) (turns: float) =
      [| for i in 0 .. floors - 1 do
             let t = float i / float (floors - 1)
             let half = 7000.0 * (1.0 - 0.4 * t)
             let plane = Plane(origin + Vector3d(0.0, 0.0, float i * floorHeight), Vector3d.ZAxis)
             let slab = Box(plane, Interval(-half, half), Interval(-half, half), Interval(0.0, 450.0)).ToBrep()
             slab.Rotate(t * turns * 2.0 * Math.PI, Vector3d.ZAxis, origin) |> ignore
             slab, Color.FromArgb(int (40.0 + 200.0 * t), int (160.0 - 50.0 * t), int (210.0 - 160.0 * t)) |]

  let slabs =
      Array.concat [
          tower (Point3d(0.0, 0.0, 0.0)) 36 0.25
          tower (Point3d(30000.0, 6000.0, 0.0)) 26 -0.2
          tower (Point3d(10000.0, 28000.0, 0.0)) 18 0.15
      ]

  // The geometry is computed on the background thread, the document is changed on Rhino's UI thread.
  Caddis.Script.OnUi(fun () ->
      let doc = Rhino.RhinoDoc.ActiveDoc
      for slab, color in slabs do
          let attributes = new ObjectAttributes(ColorSource = ObjectColorSource.ColorFromObject, ObjectColor = color)
          doc.Objects.AddBrep(slab, attributes) |> ignore)

  printfn "Added %d floor slabs." slabs.Length
  ```
  </details>
- `c2` sets up the view with Rhino commands, via `caddis_command`:
  `-_SetActiveViewport Perspective`, `-_MaxViewport`, `-_SetDisplayMode _Viewport=_Active _Mode=_Shaded`,
  four times `-_RotateView _Right`, and `_Zoom _All _Extents`.
- `r3` computes the volumes of the slabs. It uses `slabs` from `r1`: the values of earlier runs stay available.
- `x4` exports all objects to `towers.obj`, via `caddis_export`.
- `r5` runs for 12 s on the background thread.

## Example in Claude Desktop

The prompt: "Use Caddis to draw a Triangle, find the incircle center, divide into 3 triangles and recurse 10 times, fade out color".
The agent ran F# code in Rhino and captured the Top view to check its result. After the first capture it changed the draw order, so that the darker levels show.

![Claude Desktop with the prompt, the agent's runs with its two captures of the Top view, and Caddis for Rhino among the connectors](Docs/Screen-Claude.png)

In Rhino 9: the subdivided triangle in the Top view, and the Caddis panel with the code of the first run, which you can run again or export.

![Rhino with the subdivided triangle in the Top view, and the Caddis panel showing the F# code of run r1](Docs/Screen-Rhino.png)

## Development

### Local builds

To run a local build while Caddis is installed from Yak, see [Dev/README.md](../Dev/README.md).

Without Caddis installed, build it with `dotnet build Caddis.Rhino/Caddis.Rhino.fsproj`,
then drag `Caddis.Rhino/bin/Debug/net8.0/Caddis.Rhino.rhp` into Rhino 8.
Rhino on .NET Framework loads the build in `bin/Debug/net48` next to it, Rhino 9 the one in `bin/Debug/net10.0`.
The net10.0 build uses FSharp.Compiler.Service 43.12.401 and FSharp.Core 10.1.401, like Fesh.Rhino for Rhino 9.

### Yak releases

Build and release CI use the same [packaging action](../.github/actions/package-rhino/action.yml).
It publishes the plugin and its dependencies into the repository's `bin/publish/rhino/rh8/net8.0`, `bin/publish/rhino/rh8/net48` and `bin/publish/rhino/rh9/net10.0`,
and adds the Yak manifest, logo and license to `rh8` and `rh9`.
Then [build-yak](../.github/actions/build-yak/action.yml) builds two distributions of the same version from them:
`bin/publish/rhino/caddis-<version>-rh8_19-any.yak` for Rhino 8 and `bin/publish/rhino/caddis-<version>-rh9_0-any.yak` for Rhino 9.
The package manager gives each Rhino version only its own distribution.

The [Rhino release workflow](../.github/workflows/release-rhino.yml) runs for a version tag, see [Releases](../README.md#releases).
It builds, tests, publishes, checks the tag against the changelog, signs, builds both packages and pushes them to Yak.
Build CI also creates them on every push and pull request to `main`, unsigned.
It needs a Yak CI token: generate one with `yak.exe login --ci` and save it as the repository Actions secret `YAK_TOKEN`.

Before it builds the packages, the workflow signs `Caddis.Rhino.rhp` and every other `.rhp`, `.dll` and `.exe` in them that has no valid signature yet,
with Azure Trusted Signing and the account in [signing-metadata.json](../.github/signing-metadata.json), as the [Revit installer](../Caddis.Revit/README.md#releases) does.
This includes dependencies that their publishers don't sign, e.g. Avalonia. FSharp.Core, FSharp.Compiler.Service and the other files of Microsoft keep Microsoft's signature. Signing needs:

1. A GitHub environment `releaseRhino` in the repository settings.
2. A federated credential for the subject `repo:goswinr@884885/Caddis@1405302261:environment:releaseRhino` on the Azure app registration of the Revit release,
   which has the role 'Artifact Signing Certificate Profile Signer', formerly 'Trusted Signing Certificate Profile Signer'.
3. Its ids as the Actions secrets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID` of the environment `releaseRhino`, or of the repository.
