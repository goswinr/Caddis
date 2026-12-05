namespace Caddis

open System
open System.IO
open System.Runtime.InteropServices

/// The progress state of a taskbar button.
[<RequireQualifiedAccess>]
type TaskbarProgress =
    /// No progress shown, as before the run.
    | NoProgress
    /// A bar that moves without end: a run is in progress.
    | Indeterminate
    /// A full yellow bar: a run waits to start.
    | Paused

/// The taskbar button of the app's main window, see RunFrame. Called on the frame's thread only.
type ITaskbarButton =
    abstract SetProgress: window: nativeint * progress: TaskbarProgress -> unit
    /// Shows the Caddis badge on the button, with a description for screen readers, or removes it with None.
    abstract SetBadge: window: nativeint * description: string option -> unit

/// The ITaskbarList3 COM interface of the Windows shell, with the methods of ITaskbarList and ITaskbarList2 first, in their order.
/// see https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-itaskbarlist3
[<ComImport; Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"); InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>]
type internal ITaskbarList3 =
    // ITaskbarList
    abstract HrInit: unit -> unit
    abstract AddTab: hwnd: nativeint -> unit
    abstract DeleteTab: hwnd: nativeint -> unit
    abstract ActivateTab: hwnd: nativeint -> unit
    abstract SetActiveAlt: hwnd: nativeint -> unit
    // ITaskbarList2
    abstract MarkFullscreenWindow: hwnd: nativeint * fullscreen: int -> unit
    // ITaskbarList3
    abstract SetProgressValue: hwnd: nativeint * completed: uint64 * total: uint64 -> unit
    abstract SetProgressState: hwnd: nativeint * flags: int -> unit
    abstract RegisterTab: tab: nativeint * mdi: nativeint -> unit
    abstract UnregisterTab: tab: nativeint -> unit
    abstract SetTabOrder: tab: nativeint * insertBefore: nativeint -> unit
    abstract SetTabActive: tab: nativeint * mdi: nativeint * flags: uint32 -> unit
    abstract ThumbBarAddButtons: hwnd: nativeint * count: uint32 * buttons: nativeint -> unit
    abstract ThumbBarUpdateButtons: hwnd: nativeint * count: uint32 * buttons: nativeint -> unit
    abstract ThumbBarSetImageList: hwnd: nativeint * imageList: nativeint -> unit
    abstract SetOverlayIcon: hwnd: nativeint * icon: nativeint * [<MarshalAs(UnmanagedType.LPWStr)>] description: string -> unit
    abstract SetThumbnailTooltip: hwnd: nativeint * [<MarshalAs(UnmanagedType.LPWStr)>] tip: string -> unit
    abstract SetThumbnailClip: hwnd: nativeint * clip: nativeint -> unit


/// The Caddis badge for the taskbar button: the images of badge.ico, embedded in Caddis.Core. Docs/img/makeAllSizes.ps1 makes it from the logo.
module BadgeIcon =

    /// The images in the ICO file, as their width and the bytes of one RT_ICON resource each, a PNG or a DIB.
    let parse (ico: byte[]) : (int * byte[]) list =
        use r = new BinaryReader(new MemoryStream(ico))
        let _reserved = r.ReadUInt16()
        let kind = r.ReadUInt16()
        let count = int (r.ReadUInt16())
        if kind <> 1us then failwith "Not an icon file."
        [
            for _ in 1..count do
                let width = int (r.ReadByte())
                let _height = r.ReadByte()
                let _colors = r.ReadByte()
                let _reserved = r.ReadByte()
                let _planes = r.ReadUInt16()
                let _bits = r.ReadUInt16()
                let size = int (r.ReadUInt32())
                let offset = int (r.ReadUInt32())
                (if width = 0 then 256 else width), Array.sub ico offset size
        ]

    /// The images of the embedded badge.ico.
    let images: Lazy<(int * byte[]) list> =
        lazy
            (use s = typeof<ITaskbarButton>.Assembly.GetManifestResourceStream "Caddis.Core.Indicator.badge.ico"
             use m = new MemoryStream()
             s.CopyTo m
             parse (m.ToArray()))

    /// The smallest image at least the given size, else the largest one.
    let select (size: int) : int * byte[] =
        let all = images.Force() |> List.sortBy fst
        match all |> List.tryFind (fun (w, _) -> w >= size) with
        | Some img -> img
        | None -> List.last all

    /// An icon handle for the image of the given size. Free it with Win32.DestroyIcon. Windows only.
    let create (size: int) : nativeint =
        let width, bytes = select size
        // 0x00030000: the version of the icon format, as the function expects
        Win32.CreateIconFromResourceEx(bytes, uint32 bytes.Length, true, 0x00030000u, width, width, 0u)


/// The taskbar button through the shell's ITaskbarList3. Create it on an STA thread and use it only there.
/// If the shell has no taskbar, e.g. on a server without Explorer, it does nothing.
type TaskbarButton private (list: ITaskbarList3 option) =

    let mutable icon = 0n

    let call (f: ITaskbarList3 -> unit) =
        match list with
        | Some l -> (try f l with _ -> ()) // e.g. the window has no taskbar button
        | None -> ()

    /// The size of a small icon at the DPI of the window, as the taskbar shows overlays.
    let iconSize (window: nativeint) =
        try Win32.GetSystemMetricsForDpi(Win32.SM_CXSMICON, uint32 (Win32.dpiOf window))
        with _ -> Win32.GetSystemMetrics Win32.SM_CXSMICON

    let freeIcon () =
        if icon <> 0n then
            Win32.DestroyIcon icon |> ignore
            icon <- 0n

    /// A button that does nothing if the shell's taskbar can't be reached.
    static member Create() : ITaskbarButton =
        let list =
            try
                let t = Type.GetTypeFromCLSID(Guid "56FDF344-FD6D-11d0-958A-006097C9A090") // CLSID_TaskbarList
                let l = Activator.CreateInstance t :?> ITaskbarList3
                l.HrInit()
                Some l
            with _ ->
                None
        new TaskbarButton(list)

    /// A button that does nothing, as without Explorer.
    static member Unavailable() : ITaskbarButton = new TaskbarButton(None)

    interface ITaskbarButton with

        member _.SetProgress(window, progress) =
            call (fun l ->
                match progress with
                | TaskbarProgress.NoProgress -> l.SetProgressState(window, 0) // TBPF_NOPROGRESS
                | TaskbarProgress.Indeterminate -> l.SetProgressState(window, 0x1) // TBPF_INDETERMINATE
                | TaskbarProgress.Paused ->
                    l.SetProgressValue(window, 1UL, 1UL)
                    l.SetProgressState(window, 0x8)) // TBPF_PAUSED, yellow

        member _.SetBadge(window, description) =
            match description with
            | Some text ->
                if icon = 0n then icon <- (try BadgeIcon.create (iconSize window) with _ -> 0n)
                if icon <> 0n then call (fun l -> l.SetOverlayIcon(window, icon, text))
            | None ->
                call (fun l -> l.SetOverlayIcon(window, 0n, null))
                freeIcon ()
