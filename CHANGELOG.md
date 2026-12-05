# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.3.11] - 2026-12-05

### Changed
- The panel's buttons line up at any width of the panel: `Stop`, `Reset` and `Set up…` have one width in a column at the right, and so do `Export all`, `Run again` and `Export`, with `Export` right below `Export all`. While a run is in progress, `Cancel` takes the place of `Reset` instead of pushing it aside.
- Each button in the panel has an icon before its text, e.g. a square on `Stop` and an arrow into a tray on `Export`.
- Setting up Claude Code, Codex and Claude Desktop moved to the top of the panel's settings, where each agent has a row with its state in words, e.g. `in another Rhino`, and `Set up` or `Switch here`. The panel's `Agents` row lists the agents that are set up and how long ago their latest request came; while none is set up for this app, its `Set up…` unfolds the settings.
- The panel shows the server's address without `http://`, e.g. `127.0.0.1:7810`, so the port stays visible in narrow panels. A click still copies the whole URL.

### Fixed
- On .NET Framework, in Rhino 8 started on .NET Framework and in Revit 2024, a background run that was cancelled or timed out could, rarely, end as a runtime error, stay `running` for good, or keep every later run from starting until the app restarted. Caddis stops such a run by aborting its thread, and the abort could arrive after the run's code had already returned. The run's thread now waits for that abort where Caddis handles it.

## [0.3.10] - 2026-12-05

### Added
- While Caddis runs F# code, commands or an export in Rhino, Revit or AutoCAD on Windows, a dark yellow frame surrounds the drawing area, with a label such as `Caddis running r12 · 4 s` at the top. It is drawn by a thread of Caddis, so it stays live and keeps counting while a run blocks the app, and it moves with the window. It frames Revit's open views, also tiled ones, AutoCAD's drawing area, and Rhino's viewports, also floating ones. Viewport captures don't show it.
- When a run waits to start, e.g. in Revit while a dialog is open, the label says so after half a second: `Caddis r12 waits for Revit: finish the command or close the dialog`. While Windows counts the app as not responding during a run on its UI thread, the label adds `Revit waits for it`.
- The app's taskbar button shows a Caddis badge and a moving progress bar during a run, a full yellow bar while a run waits, so it can be seen also when the app is minimized or covered. A finished run stays shown for 1.5 s, so that short runs don't flash.
- The panel's `F# session` row shows the same text on the same yellow while a run waits or runs. The setting `Frame the drawing area while a run is in progress` (`showRunIndicator`, on by default) turns the frame and the badge off.

### Changed
- Rhino on Windows no longer redraws all viewports before each run to show its yellow border, which makes runs faster in heavy models. The frame replaces the border. Rhino on Mac keeps the border, now with the label of the run.
- The time of a running run in the panel's list is on the same yellow as the frame.
- In the panel's list of runs, the line of F# code is in a monospace font on a slightly gray background, so that runs of F# code (`r1`) stand out from commands (`c2`) and exports (`x3`), which stay plain text.

### Fixed
- The description of `caddis_command` in Rhino and AutoCAD tells agents to give the names of views, layers, blocks and other things in the document without `_`. It only told them to prefix commands and options with `_`, so an agent ran `-_SetActiveViewport _Top`, which failed because Rhino has no view of that name.

## [0.3.9] - 2026-11-22

### Added
- Beside each agent's name the panel shows how long ago its latest request to this app came, e.g. `just now` or `2.5 min ago`, and its tooltip names the request, e.g. `caddis_eval`. Caddis tells the agent by the client name that it sends when it starts an MCP session. The tooltip of the server's URL lists the latest request of every MCP client, also of those the panel doesn't set up, e.g. Cursor.
- The tooltips of the panel's `Set up` and `Switch here` buttons say step by step what they do: the program they run and where it was found, the exact commands, the config file the agent writes, the extension file for Claude Desktop and how it is opened, and how `Switch here` asks the other app for its port.

### Changed
- The panel names the agents' states for what they are, where the agent's config points, not whether it is connected: MCP over HTTP has no lasting connection. `active` is now `set up`, `inactive` is `set up elsewhere`, and its button `Activate` is `Switch here`.

### Fixed
- When Caddis starts after Claude Desktop, the extension tells Claude Desktop only once to list the tools again. On a busy computer two of its checks whether Caddis answers could overlap, and each started an MCP session and told Claude Desktop.

## [0.3.8] - 2026-11-19

### Added
- The Yak packages for Rhino 8 and Rhino 9 are code-signed with Azure Trusted Signing, like the Revit and AutoCAD installers: Caddis.Rhino.rhp and every DLL in them that its publisher did not sign, so that Windows, antivirus programs and IT policies can tell who published them and that they were not changed.

## [0.3.7] - 2026-11-17

### Changed
- The README guides people new to coding in five steps from installing Caddis to the first request, with screenshots of the panel's `Set up` buttons and of the extension's port in Claude Desktop. A new Feedback section asks for screenshots and logs in issues and says where each app writes its log.

### Fixed
- On Windows, the Caddis panel recovers within a few seconds if it misses a wake-up from its UI dispatcher and stops repainting while the app still responds, as seen in Revit after the upgrade of an old model was cancelled. While the server runs, Caddis notes this in the app's log.

## [0.3.6] - 2026-11-14

### Added
- MCP resources: the skill files that NuGet packages ship in skills, e.g. the guide of Rhino.Scripting for agents, are listed by resources/list and read by resources/read once an assembly of the package is loaded.
- A click on the server's URL in the panel copies it, and a right-click also offers the URL that AI agents connect to.

### Changed
- The panel has a clearer layout: the server, the F# session and the agents each have a row with a dot for their state and their own buttons, and `Cancel` shows only while a run is in progress. A `Settings` row with a gear unfolds the settings right below it, one per line, so they don't move when the panel is resized. In narrow panels, e.g. AutoCAD's palette, the logo is hidden to leave room for the status.
- The panel lists runs with an icon of their status, green for ok, red for errors, amber for timeouts, with their start time like `14:52`, and with durations like `12.2 s` instead of `12175 ms`. A run in progress shows `running ..` on yellow in place of its duration. A header above the tabs names the selected run with its status, duration, start time and thread, and has `Run again` and `Export` on both tabs.
- The `Output` tab colors the section lines and errors, searches with Ctrl+F, and shows the errors of a failed run first.
- Internal errors of Caddis show in an amber notice instead of a red button, since agents go on after most of them, so red is only for runs that failed. An update and a missing .NET SDK show in blue notices.

## [0.3.5] - 2026-11-08

### Changed
- The READMEs, plugin descriptions, dialogs, MCP server titles and Claude Desktop extensions use consistent app names and descriptions, including AutoCAD. The Revit guide uses the labels shown on its ribbon.
- Revit and AutoCAD: the installer window says that the downloaded installer can be deleted after installation.

## [0.3.4] - 2026-11-07

### Added
- AutoCAD: Caddis runs in AutoCAD 2025 and later, with the same F# session, MCP tools and panel as in Rhino and Revit, a `Caddis` tab on the ribbon, `caddis_command` for AutoCAD commands and `caddis_dialog` for the dialogs they open. The results of F# runs and commands include what they wrote to AutoCAD's command line. `caddis_describe` shows the docs of the AutoCAD API, from the XML docs in Autodesk's AutoCAD.NET packages, which Caddis brings along with their license, since AutoCAD doesn't install them. Install it with `Caddis.AutoCAD-autocad-Setup.exe` from the release: it registers a bundle that every AutoCAD from 2025 on loads, picks the build for the .NET 8 or 10 that AutoCAD runs on, and offers updates when AutoCAD starts.

### Changed
- Revit: the dialogs of the updater, e.g. the one that offers a newer Caddis when Revit starts, have a link 'What is this?' at the bottom to the Caddis repository on GitHub. They come from a separate program, so it wasn't clear where they come from.

## [0.3.3] - 2026-10-26

### Added
- Rhino: while NuGet packages can be used, the MCP instructions suggest the package Rhino.Scripting.FSharp to the agent, with the 900+ functions of rhinoscriptsyntax as in Python, for common tasks like adding objects, layers, names, colors and user text. Models know these functions well, so they guess fewer RhinoCommon names and overloads.
- Rhino: Caddis doesn't start a run while Fesh.Rhino runs a script, and tells the agent why. Before, with either in background mode, both could change the document at the same time. Fesh.Rhino 0.36.1 and later also don't start a script while Caddis runs one, and keeps the `rs.Print` output of Caddis runs out of its log.

### Changed
- The extension of Claude Desktop gets the same instructions as Caddis while Caddis isn't running, with the NuGet packages of the app or the advice to install the .NET SDK.

### Fixed
- Rhino: an Esc pressed in Rhino before a run, e.g. to deselect objects, no longer makes `rs.EscapeTest()` of Rhino.Scripting raise right at the start of the run. Caddis clears Rhino.Scripting's Esc state before each run, as Fesh.Rhino does.

## [0.3.2] - 2026-10-26

### Added
- While a newer Caddis is available, or installed and waiting for a restart, the panel shows a notice at its top, in Rhino and Revit.
- Rhino: when Rhino starts, Caddis asks Yak for a newer release for this Rhino. The panel's settings and the `Caddis` command show whether this is the latest version, or that a newer one is available in the `PackageManager` or installed and loaded when Rhino restarts.
- Rhino: Caddis saves whether its panel is shown and where when Rhino closes, in `panel-rhino8.json` or `panel-rhino9.json`, and moves it back at the next start if Rhino shows it elsewhere, e.g. after an update of Caddis. Docked, it goes back to the tabs of a panel it was docked with; floating, to its place on the screen, on Windows.

## [0.3.1] - 2026-10-26

### Changed
- The window of the Revit installer closes after 30 seconds. Its button counts down the seconds, clicking it keeps the window open.

### Fixed
- The link to the README in the messages of the Revit installer opens the README of Caddis for Revit, it pointed to a heading that doesn't exist.
- In the panel's list of runs, the time of a running run counts up every second. It stayed at the time when the run was first listed.
- On Windows, `Set up` for Claude Desktop starts Claude Desktop with the extension, from its installer or its MSIX package of the Microsoft Store. Windows asked which app to open the `.mcpb` file with, since Claude Desktop isn't the app for `.mcpb` files.
- The panel shows whether Claude Desktop from its MSIX package has the extension installed. It looked for its settings in `%APPDATA%\Claude`, the MSIX package has them in its own folder.

## [0.3.0] - 2026-10-17

### Added
- Internal errors of Caddis, e.g. when the F# session can't be created, are kept apart from its other messages, which can't push them out anymore. While there are any, the panel shows an `Errors` button with a red exclamation mark, in Rhino and Revit; it lists them newest first and can clear them.
- The panel's code view has `Run again` to run the code of the selected F# run again, as a new run in the current F# session.
- When the server starts, Rhino prints the commands to add Caddis to Claude Code (`claude mcp add ...`) and Codex (`codex mcp add ...`) to its command line.
- In Revit, unseen errors also turn the ribbon's `Info` button red with an exclamation mark and their number, and the Info dialog lists the latest ones above the other messages. In `revit.log` they are marked with `ERROR`.
- While the server runs, the panel shows whether Claude Code and Codex connect to this app: `active`, `not set up` with a `Set up` button that runs `claude mcp add ...` or `codex mcp add ...`, or `inactive` with an `Activate` button. The commands are in the buttons' tooltips, a right-click on an agent copies them.
- For development, the files in `Dev`, e.g. `Rhino8.cmd` or `Revit2026.cmd`, start Rhino or Revit with a local build of Caddis, while the installed Caddis stays installed for every other start. In Revit 2025 and later the loader loads Caddis.Revit from the folder in the environment variable `CADDIS_REVIT_DEV` if it is set.
- With two instances of an app, e.g. two Revits, `Activate` in the second one takes over the port where the agents connect, once the first one is idle with no run in progress. The first one moves to another port and logs that. Agents connected to the port go on with the second one, and their next tool result says that another Caddis answers now. `POST /release` asks for the port.
- Claude Desktop: Caddis as a Claude Desktop extension, `caddis-rhino.mcpb` and `caddis-revit.mcpb`, whose relay passes Claude Desktop's messages to Caddis on this computer. The panel shows Claude Desktop too, its `Set up` makes the extension for the running app and opens it. Each GitHub release has both extensions for the default ports.
- The panel's settings show the version of Caddis. In Revit also whether it is the latest, or whether a newer one is available or downloaded, from the update check at Revit's start.
- Revit's `Info` button shows the same update status, and the `Caddis` command in Rhino shows the version.
- Caddis checks whether a .NET SDK is installed that can restore NuGet packages for `#r "nuget: ..."`. `caddis_status` reports it under `nuget`, and the description of `caddis_eval` and the MCP instructions tell the agent.
- Without that SDK the panel recommends installing it, with a button to its download page, and a failed run with `#r "nuget:"` gets a note explaining why.

### Changed
- Rhino's settings file is now `settings-rhino.json`, like `settings-revit.json` for Revit. Settings saved in `settings.json` by an earlier version are not read anymore, Rhino starts with the default settings once.

### Removed
- The token: requests need no `Authorization` header anymore, and the copied `claude mcp add` command has no `--header`. MCP clients registered with the token keep working, the header is ignored. `token.txt` is not used anymore and can be deleted.
- `NewToken` in Rhino's `Caddis` command, `New token` on Revit's ribbon and `Copy token` in the panel.
- `Copy MCP command` in the panel, `CopyMcpCommand` in Rhino's `Caddis` command and `Copy MCP` on Revit's ribbon: the panel's agents replace them. Without the panel, Rhino prints the commands for Claude Code and Codex when the server starts, and Revit's `Info` dialog shows them.
- Listening on the network: the setting `listenOnLan`, the option `ListenOnLan` in Rhino and the checkbox `Listen on the network (LAN)` in the panel and on Revit's ribbon. Caddis listens on localhost only.
- `listenOnLan` and `tokenFile` in the status and in the discovery files.

## [0.2.1] - 2026-10-11

### Fixed
- The changes of 0.2.0 reach Rhino 9 too: its upload to Yak failed. Each Rhino version is now pushed to Yak in its own release job.

## [0.2.0] - 2026-10-11

### Added
- The panel's code view has `Export` to save the code of the selected run as an `.fsx` file, and `Export all` to save all successful F# runs to one `.fsx` file, each after a comment with its id and time.

### Changed
- The `Format` button of the panel's code view is now the check box `Formatted`, set apart from the `Export` buttons.

## [0.1.0] - 2026-10-11

### Added
- An F# Interactive session hosted inside Rhino and Revit, with an HTTP server for AI agents and other clients: an MCP endpoint at `/mcp` and REST endpoints.
- Rhino 8 on .NET 8 and on .NET Framework (`/netfx`), and Rhino 9 Beta on .NET 10, as two Yak packages for Windows and Mac: `rh8_19` and `rh9_0`.
- Revit 2024 to 2027 on Windows, with the installer `Caddis.Revit-win-Setup.exe`. It registers Caddis with every installed Revit, and Caddis offers updates when Revit starts.
- Runs on the app's UI thread or in the background, with `Caddis.Script.OnUi` for calls into the app. Background runs can be cancelled and time out.
- MCP tools `caddis_eval`, `caddis_get_run`, `caddis_check`, `caddis_describe`, `caddis_status`, `caddis_cancel`, `caddis_reset`, `caddis_set_mode`, `caddis_undo`, `caddis_capture_viewport` and `caddis_export`, plus `caddis_command` in Rhino and `caddis_dialog` in Revit.
- Long runs return `running` after `waitMs` and keep going; `caddis_get_run` waits for them, and `stdoutOffset` polls only new output.
- Results are compact text for the model: output, what was printed to the app's command line, notes, compiler messages, stack traces trimmed to the script, the ids of created, changed and deleted objects, and images saved by the run.
- Type-checks against the current session without running, and signatures with XML docs of the loaded assemblies, with a search of names and suggestions for misspelled ones.
- Undo of a run, viewport captures as PNG, and export to the file formats the app can write.
- Rhino: `caddis_command` runs command macros like typed at the command line, and cancels a command that waits for input its macro doesn't give. The setting `CancelWaitingCommands` does the same for commands started by scripts.
- Rhino: a dark yellow border around the viewports while a run is in progress.
- Revit: runs on the UI thread run in Revit's API context, each in a transaction group: one undo step if it succeeds, rolled back if it fails. Warnings become notes. `Caddis.Revit.Script` has `Doc`, `UiDoc`, `UiApp`, `Transact` and `OnUi`.
- Revit: `caddis_dialog` lists Revit's open modal dialogs and presses their buttons, since a dialog blocks all calls into Revit.
- A panel in Rhino and a dockable pane in Revit, in the app's light or dark theme: server state, settings, recent runs, and the output and code of a run, with F# highlighting and formatting.
- The `Caddis` command in Rhino and the `Caddis` ribbon tab in Revit.
- Scripts can check the conditional compilation symbols `CADDIS`, `RHINO`, `REVIT`, `NETFRAMEWORK`, `NET` and `NETCOREAPP`.
- Rhino and Revit have their own port, 7810 and 7820, and MCP name, `caddis-rhino` and `caddis-revit`, so that both can run at the same time.
- Security: a bearer token shared by both apps, localhost by default with LAN opt-in, and requests from web pages are rejected.
