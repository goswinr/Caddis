namespace Caddis.Rhino

open System
open System.Drawing
open System.Reflection
open Rhino
open Rhino.Display
open Rhino.Geometry
open Caddis

/// Draws a dark yellow border along the edges of every viewport, and the label of the run at the top of the active one, see RunBorder.
type RunBorderConduit() =
    inherit DisplayConduit()

    static let color =
        let r, g, b = RunIndicatorColors.frame
        Color.FromArgb(int r, int g, int b)

    static let textColor =
        let r, g, b = RunIndicatorColors.text
        Color.FromArgb(int r, int g, int b)

    /// In logical pixels, scaled on high DPI monitors.
    static let thickness = 4.0

    /// The height of the label's text in logical pixels.
    static let textHeight = 12.0

    static let pointerField = typeof<DisplayPipeline>.GetField("m_ptr", BindingFlags.NonPublic ||| BindingFlags.Instance)

    /// True if the pipeline draws the view on the screen. A capture, e.g. RhinoView.CaptureToBitmap by caddis_capture_viewport
    /// or by a script, draws a copy of the viewport with another pipeline, and DisplayPipeline.IsInViewCapture is false then.
    /// RhinoCommon can only tell them apart by their native pointers. If its internals changed, the border shows in captures too.
    static let isOnScreen (e: DrawEventArgs) =
        match e.Viewport.ParentView with
        | null -> false
        | view ->
            try
                isNull pointerField
                || (pointerField.GetValue e.Display :?> IntPtr) = (pointerField.GetValue view.DisplayPipeline :?> IntPtr)
            with _ ->
                true

    /// The label of the run, e.g. "Caddis running r12 · 4 s".
    member val Label = "" with get, set

    override this.DrawForeground(e: DrawEventArgs) =
        // not in captures, prints, or around the details of a layout
        if
            not e.Display.IsInViewCapture
            && not e.Display.IsPrinting
            && e.Viewport.ViewportType <> ViewportType.DetailViewport
            && isOnScreen e
        then
            let scale = float e.Display.DpiScale
            let t = max 1 (int (round (thickness * scale)))
            let size = e.Viewport.Size
            let w, h = size.Width, size.Height
            // four filled bars, so that the border ends at the edges whatever the stroke alignment of Draw2dRectangle
            for bar in [ Rectangle(0, 0, w, t); Rectangle(0, h - t, w, t); Rectangle(0, t, t, h - 2 * t); Rectangle(w - t, t, t, h - 2 * t) ] do
                e.Display.Draw2dRectangle(bar, Color.Transparent, 0, color)
            // the label hangs from the middle of the top bar of the active view, like a tab
            let isActive =
                match RhinoDoc.ActiveDoc with
                | null -> false
                | doc -> not (isNull doc.Views.ActiveView) && obj.ReferenceEquals(doc.Views.ActiveView, e.Viewport.ParentView)
            if isActive && not (String.IsNullOrEmpty this.Label) then
                let height = int (round (textHeight * scale))
                let top = float t + 2.0 * scale
                let at = Point2d(float w / 2.0, top + float height / 2.0)
                let textBox = e.Display.Measure2dText(this.Label, at, true, 0.0, height, "Segoe UI")
                let padX = int (round (8.0 * scale))
                let padY = int (round (2.0 * scale))
                let box = Rectangle(textBox.Left - padX, 0, textBox.Width + 2 * padX, t + textBox.Height + 2 * padY + int (round (2.0 * scale)))
                e.Display.Draw2dRectangle(box, Color.Transparent, 0, color)
                e.Display.Draw2dText(this.Label, textColor, at, true, height, "Segoe UI")


/// The border around all viewports while a run is in progress, in Rhino on Mac, so that the person working in Rhino
/// sees that an agent's script or commands are running. In UI-thread mode it explains why Rhino is blocked,
/// in background mode it warns that the document might change while they work.
/// On Windows Caddis.Core draws a frame of its own windows instead, see RunIndicator: it stays live while a run blocks Rhino's UI thread.
module RunBorder =

    let private conduit = lazy (new RunBorderConduit())

    /// Shows the state of the run indicator and redraws the views of all open documents, if it changed. Call on the UI thread.
    /// The redraw happens at once, so for a run on the UI thread the border is drawn before the run blocks Rhino.
    let show (state: RunIndicatorState) =
        let c = conduit.Value
        let visible = state.phase <> IndicatorPhase.Hidden
        if c.Enabled <> visible || c.Label <> state.label then
            c.Label <- state.label
            c.Enabled <- visible
            for doc in RhinoDoc.OpenDocuments() do
                doc.Views.Redraw()
