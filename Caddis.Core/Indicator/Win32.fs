namespace Caddis

open System
open System.Runtime.InteropServices
open System.Text

/// The Win32 functions of the run indicator, see RunFrame. Windows only: Caddis.Core also runs in Rhino on Mac,
/// where none of them may be called. Functions that are safe to call on windows of a busy UI thread are marked so:
/// they send no messages to the window's thread and never block on it.
module internal Win32 =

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

    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type PAINTSTRUCT =
        val mutable hdc: nativeint
        val mutable fErase: int
        val mutable rcPaint: RECT
        val mutable fRestore: int
        val mutable fIncUpdate: int
        val mutable reserved0: int64
        val mutable reserved1: int64
        val mutable reserved2: int64
        val mutable reserved3: int64

    [<UnmanagedFunctionPointer(CallingConvention.Winapi)>]
    type WndProc = delegate of hwnd: nativeint * msg: uint32 * wParam: nativeint * lParam: nativeint -> nativeint

    [<UnmanagedFunctionPointer(CallingConvention.Winapi)>]
    type WinEventProc =
        delegate of hook: nativeint * event: uint32 * hwnd: nativeint * idObject: int * idChild: int * thread: uint32 * time: uint32 -> unit

    [<Struct; StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)>]
    type WNDCLASSEX =
        val mutable cbSize: uint32
        val mutable style: uint32
        val mutable lpfnWndProc: nativeint
        val mutable cbClsExtra: int
        val mutable cbWndExtra: int
        val mutable hInstance: nativeint
        val mutable hIcon: nativeint
        val mutable hCursor: nativeint
        val mutable hbrBackground: nativeint
        val mutable lpszMenuName: string
        val mutable lpszClassName: string
        val mutable hIconSm: nativeint

    // --- window styles and messages ---

    let WS_POPUP = 0x80000000u
    let WS_DISABLED = 0x08000000u
    let WS_EX_LAYERED = 0x00080000u
    let WS_EX_TRANSPARENT = 0x00000020u
    let WS_EX_NOACTIVATE = 0x08000000u
    let WS_EX_TOOLWINDOW = 0x00000080u
    let WS_EX_TOPMOST = 0x00000008u
    let GWL_EXSTYLE = -20
    let LWA_ALPHA = 0x2u

    let WM_DESTROY = 0x0002u
    let WM_PAINT = 0x000Fu
    let WM_ERASEBKGND = 0x0014u
    let WM_MOUSEACTIVATE = 0x0021u
    let WM_NCHITTEST = 0x0084u
    let WM_TIMER = 0x0113u
    let WM_APP = 0x8000u
    let MA_NOACTIVATE = 3n
    let HTTRANSPARENT = -1n

    let HWND_MESSAGE = -3n
    let HWND_TOP = 0n

    let SWP_NOSIZE = 0x0001u
    let SWP_NOMOVE = 0x0002u
    let SWP_NOZORDER = 0x0004u
    let SWP_NOACTIVATE = 0x0010u
    let SWP_SHOWWINDOW = 0x0040u
    let SWP_NOOWNERZORDER = 0x0200u

    let GW_HWNDNEXT = 2u
    let GW_HWNDPREV = 3u
    let GA_ROOT = 2u

    let DT_CENTER = 0x0001u
    let DT_VCENTER = 0x0004u
    let DT_SINGLELINE = 0x0020u
    let DT_CALCRECT = 0x0400u
    let DT_NOPREFIX = 0x0800u
    let DT_END_ELLIPSIS = 0x8000u
    let TRANSPARENT = 1

    let EVENT_SYSTEM_FOREGROUND = 0x0003u
    let EVENT_SYSTEM_MINIMIZESTART = 0x0016u
    let EVENT_SYSTEM_MINIMIZEEND = 0x0017u
    let EVENT_OBJECT_LOCATIONCHANGE = 0x800Bu
    let WINEVENT_OUTOFCONTEXT = 0u
    let OBJID_WINDOW = 0

    let DWMWA_CLOAKED = 14
    let MONITOR_DEFAULTTONEAREST = 2u
    let SM_CXSMICON = 49

    /// DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
    let PER_MONITOR_AWARE_V2 = -4n

    // --- user32 ---

    [<DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern uint16 RegisterClassExW(WNDCLASSEX& wc)

    [<DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern nativeint CreateWindowExW(
        uint32 exStyle, string className, string windowName, uint32 style, int x, int y, int width, int height,
        nativeint parent, nativeint menu, nativeint instance, nativeint param)

    [<DllImport("user32.dll")>]
    extern bool DestroyWindow(nativeint hwnd)

    [<DllImport("user32.dll")>]
    extern nativeint DefWindowProcW(nativeint hwnd, uint32 msg, nativeint wParam, nativeint lParam)

    [<DllImport("user32.dll")>]
    extern int GetMessageW(MSG& msg, nativeint hwnd, uint32 min, uint32 max)

    [<DllImport("user32.dll")>]
    extern bool TranslateMessage(MSG& msg)

    [<DllImport("user32.dll")>]
    extern nativeint DispatchMessageW(MSG& msg)

    [<DllImport("user32.dll")>]
    extern bool PostMessageW(nativeint hwnd, uint32 msg, nativeint wParam, nativeint lParam)

    [<DllImport("user32.dll")>]
    extern void PostQuitMessage(int exitCode)

    [<DllImport("user32.dll")>]
    extern unativeint SetTimer(nativeint hwnd, unativeint id, uint32 ms, nativeint proc)

    [<DllImport("user32.dll")>]
    extern bool KillTimer(nativeint hwnd, unativeint id)

    [<DllImport("user32.dll")>]
    extern bool SetWindowPos(nativeint hwnd, nativeint insertAfter, int x, int y, int cx, int cy, uint32 flags)

    [<DllImport("user32.dll")>]
    extern nativeint BeginDeferWindowPos(int count)

    [<DllImport("user32.dll")>]
    extern nativeint DeferWindowPos(nativeint info, nativeint hwnd, nativeint insertAfter, int x, int y, int cx, int cy, uint32 flags)

    [<DllImport("user32.dll")>]
    extern bool EndDeferWindowPos(nativeint info)

    [<DllImport("user32.dll")>]
    extern bool SetLayeredWindowAttributes(nativeint hwnd, uint32 key, byte alpha, uint32 flags)

    [<DllImport("user32.dll")>]
    extern bool InvalidateRect(nativeint hwnd, nativeint rect, bool erase)

    [<DllImport("user32.dll")>]
    extern nativeint BeginPaint(nativeint hwnd, PAINTSTRUCT& ps)

    [<DllImport("user32.dll")>]
    extern bool EndPaint(nativeint hwnd, PAINTSTRUCT& ps)

    [<DllImport("user32.dll")>]
    extern int FillRect(nativeint hdc, RECT& rect, nativeint brush)

    [<DllImport("user32.dll", CharSet = CharSet.Unicode)>]
    extern int DrawTextW(nativeint hdc, string text, int count, RECT& rect, uint32 format)

    [<DllImport("user32.dll")>]
    extern bool GetClientRect(nativeint hwnd, RECT& rect)

    /// Only for the frame's own windows: it sends WM_SETTEXT.
    [<DllImport("user32.dll", CharSet = CharSet.Unicode)>]
    extern bool SetWindowTextW(nativeint hwnd, string text)

    [<DllImport("user32.dll")>]
    extern nativeint SetWinEventHook(uint32 eventMin, uint32 eventMax, nativeint hmod, WinEventProc proc, uint32 processId, uint32 threadId, uint32 flags)

    [<DllImport("user32.dll")>]
    extern bool UnhookWinEvent(nativeint hook)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern bool GetWindowRect(nativeint hwnd, RECT& rect)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern bool IsWindow(nativeint hwnd)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern bool IsWindowVisible(nativeint hwnd)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern bool IsIconic(nativeint hwnd)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern bool IsHungAppWindow(nativeint hwnd)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern nativeint GetWindow(nativeint hwnd, uint32 cmd)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern nativeint GetAncestor(nativeint hwnd, uint32 flags)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern int GetWindowLongW(nativeint hwnd, int index)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll", CharSet = CharSet.Unicode)>]
    extern int GetClassNameW(nativeint hwnd, StringBuilder name, int max)

    /// Safe on windows of a busy thread.
    [<DllImport("user32.dll")>]
    extern uint32 GetWindowThreadProcessId(nativeint hwnd, nativeint processId)

    /// The ghost window that Windows shows in place of a window that doesn't respond. Undocumented, exported by user32 since Windows Vista.
    [<DllImport("user32.dll")>]
    extern nativeint GhostWindowFromHungWindow(nativeint hwnd)

    [<DllImport("user32.dll")>]
    extern nativeint SetThreadDpiAwarenessContext(nativeint context)

    [<DllImport("user32.dll")>]
    extern nativeint MonitorFromWindow(nativeint hwnd, uint32 flags)

    [<DllImport("user32.dll")>]
    extern int GetSystemMetricsForDpi(int index, uint32 dpi)

    [<DllImport("user32.dll")>]
    extern int GetSystemMetrics(int index)

    [<DllImport("user32.dll")>]
    extern nativeint CreateIconFromResourceEx(byte[] bits, uint32 size, bool icon, uint32 version, int cx, int cy, uint32 flags)

    [<DllImport("user32.dll")>]
    extern bool DestroyIcon(nativeint icon)

    [<DllImport("user32.dll")>]
    extern nativeint GetDC(nativeint hwnd)

    [<DllImport("user32.dll")>]
    extern int ReleaseDC(nativeint hwnd, nativeint hdc)

    // --- gdi32, shcore, dwmapi, kernel32 ---

    [<DllImport("gdi32.dll")>]
    extern nativeint CreateSolidBrush(uint32 color)

    [<DllImport("gdi32.dll")>]
    extern bool DeleteObject(nativeint obj)

    [<DllImport("gdi32.dll")>]
    extern nativeint SelectObject(nativeint hdc, nativeint obj)

    [<DllImport("gdi32.dll")>]
    extern uint32 SetTextColor(nativeint hdc, uint32 color)

    [<DllImport("gdi32.dll")>]
    extern int SetBkMode(nativeint hdc, int mode)

    [<DllImport("gdi32.dll", CharSet = CharSet.Unicode)>]
    extern nativeint CreateFontW(
        int height, int width, int escapement, int orientation, int weight, uint32 italic, uint32 underline, uint32 strikeOut,
        uint32 charSet, uint32 outPrecision, uint32 clipPrecision, uint32 quality, uint32 pitchAndFamily, string face)

    [<DllImport("shcore.dll")>]
    extern int GetDpiForMonitor(nativeint monitor, int dpiType, uint32& dpiX, uint32& dpiY)

    /// Safe on windows of a busy thread.
    [<DllImport("dwmapi.dll")>]
    extern int DwmGetWindowAttribute(nativeint hwnd, int attribute, int& value, int size)

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode)>]
    extern nativeint GetModuleHandleW(string name)

    // --- helpers ---

    /// A COLORREF.
    let rgb (r: byte, g: byte, b: byte) = uint32 r ||| (uint32 g <<< 8) ||| (uint32 b <<< 16)

    let rectOf (hwnd: nativeint) =
        let mutable r = RECT()
        if GetWindowRect(hwnd, &r) then Some r else None

    let className (hwnd: nativeint) =
        let sb = StringBuilder 256
        GetClassNameW(hwnd, sb, sb.Capacity) |> ignore
        sb.ToString()

    /// True if DWM hides the window, e.g. on another virtual desktop. False if DWM can't tell.
    let isCloaked (hwnd: nativeint) =
        let mutable v = 0
        try DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, &v, 4) = 0 && v <> 0
        with _ -> false

    let isTopmost (hwnd: nativeint) = (uint32 (GetWindowLongW(hwnd, GWL_EXSTYLE)) &&& WS_EX_TOPMOST) <> 0u

    /// The DPI of the monitor the window is on, 96 if unknown.
    let dpiOf (hwnd: nativeint) =
        try
            let monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)
            let mutable x = 0u
            let mutable y = 0u
            if monitor <> 0n && GetDpiForMonitor(monitor, 0, &x, &y) = 0 && x > 0u then int x else 96
        with _ ->
            96

    /// GhostWindowFromHungWindow, None where user32 doesn't have it.
    let mutable private hasGhostFunction = true

    /// The ghost window Windows shows in place of the window, if it shows one.
    let ghostOf (hwnd: nativeint) : nativeint option =
        if not hasGhostFunction then
            None
        else
            try
                match GhostWindowFromHungWindow hwnd with
                | 0n -> None
                | g -> Some g
            with _ ->
                hasGhostFunction <- false
                None


/// Win32 functions for hosts that find the windows to frame, see RunIndicatorSupport.Win32Frame. Windows only.
/// They send no messages to the windows, so they work also while the app's UI thread is busy.
module NativeWindows =

    [<UnmanagedFunctionPointer(CallingConvention.Winapi)>]
    type internal EnumProc = delegate of nativeint * nativeint -> bool

    module private Native =
        [<DllImport("user32.dll")>]
        extern bool EnumChildWindows(nativeint parent, EnumProc proc, nativeint param)

        [<DllImport("user32.dll")>]
        extern nativeint GetParent(nativeint hwnd)

    /// The window's rectangle in screen coordinates as (left, top, right, bottom), in the DPI awareness of the calling thread.
    let rect (hwnd: nativeint) : (int * int * int * int) option =
        Win32.rectOf hwnd |> Option.map (fun r -> r.Left, r.Top, r.Right, r.Bottom)

    let isVisible (hwnd: nativeint) = Win32.IsWindowVisible hwnd

    let isWindow (hwnd: nativeint) = Win32.IsWindow hwnd

    let className (hwnd: nativeint) = Win32.className hwnd

    /// The parent or owner window, 0 for none.
    let parent (hwnd: nativeint) = Native.GetParent hwnd

    /// The top-level window of a child window.
    let root (hwnd: nativeint) = Win32.GetAncestor(hwnd, Win32.GA_ROOT)

    /// All descendants of the window, parents before their children.
    let descendants (hwnd: nativeint) : nativeint list =
        let found = ResizeArray<nativeint>()
        let proc = EnumProc(fun h _ -> found.Add h; true)
        Native.EnumChildWindows(hwnd, proc, 0n) |> ignore
        GC.KeepAlive proc
        List.ofSeq found
