using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Remote.Protocol.Input;
using Avalonia.Rendering;
using Avalonia.Styling;
using Avalonia.Threading;
using AvUtil;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using PurplePen.ViewModels;
using SkiaSharp;
using System;
using System.Drawing;
using System.Windows.Input;

namespace AvPurplePen;

public partial class DescriptionViewer : UserControl
{
    public static readonly StyledProperty<DescriptionData?> DescriptionDataProperty =
        AvaloniaProperty.Register<DescriptionViewer, DescriptionData?>(nameof(DescriptionData));

    public static readonly StyledProperty<SelectedLines?> SelectionProperty =
        AvaloniaProperty.Register<DescriptionViewer, SelectedLines?>(nameof(Selection), defaultBindingMode: BindingMode.TwoWay);

    // Command invoked when the user selects an item or enters text in a description popup.
    // The command parameter is a DescriptionChangeCommandData instance.
    public static readonly StyledProperty<ICommand?> DescriptionChangeCommandProperty =
        AvaloniaProperty.Register<DescriptionViewer, ICommand?>(nameof(DescriptionChangeCommand));

    // If true, row selection still works but editing popups are suppressed.
    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<DescriptionViewer, bool>(nameof(IsReadOnly));

    // If true, a newly selected line is scrolled into view.
    public static readonly StyledProperty<bool> AutoScrollSelectionIntoViewProperty =
        AvaloniaProperty.Register<DescriptionViewer, bool>(nameof(AutoScrollSelectionIntoView));

    // If true, title/course-header rows are pinned to the top of the visible sheet while scrolling.
    public static readonly StyledProperty<bool> StickyHeaderEnabledProperty =
        AvaloniaProperty.Register<DescriptionViewer, bool>(nameof(StickyHeaderEnabled));

    private SymbolDB? symbolDB;
    private DescriptionRenderer? renderer;

    // This is the flyout for the popup menu, if it is open. 
    private Flyout? flyout;

    // Raised in read-only mode when the user taps the course-name header cell.
    public event EventHandler? CourseNameTapped;

    // Raised when the user taps a course-object description line.
    public event EventHandler? CourseObjectLineTapped;

    private const int margin = 3;            // margin size in logical pixels
    private const int minCellSize = 20;      // minimum cell size in logical pixels
    private const double tapSlop = 8.0;      // maximum movement in logical pixels that still counts as a tap
    private const int courseNameTapVisualDurationMilliseconds = 180;

    private bool readOnlyTapActive;
    private IPointer? readOnlyTapPointer;
    private Avalonia.Point readOnlyTapStartPosition;
    private bool courseNameTapVisualActive;
    private int courseNameTapVisualLine = -1;
    private DispatcherTimer? courseNameTapVisualTimer;

    public DescriptionViewer()
    {
        InitializeComponent();
        drawingView.Paint += DrawingView_Paint;
        drawingView.PointerPressed += DrawingView_PointerPressed;
        drawingView.PointerMoved += DrawingView_PointerMoved;
        drawingView.PointerReleased += DrawingView_PointerReleased;
        drawingView.PointerCaptureLost += DrawingView_PointerCaptureLost;
        UpdateView();
    }

    public DescriptionData? DescriptionData
    {
        get => GetValue(DescriptionDataProperty);
        set => SetValue(DescriptionDataProperty, value);
    }

    public delegate void DescriptionChangedHandler(object sender, DescriptionChangeKind kind, int line, int box, object newValue);

    // Indicates which line(s) are selected, or null for
    // nothing selected.
    public SelectedLines? Selection {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    // Command invoked when the user selects an item or enters text in a description popup.
    // The command parameter is a DescriptionChangeCommandData instance.
    public ICommand? DescriptionChangeCommand {
        get => GetValue(DescriptionChangeCommandProperty);
        set => SetValue(DescriptionChangeCommandProperty, value);
    }

    // If true, row selection is allowed but changing the course description is not.
    public bool IsReadOnly {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    // If true, selected rows are brought into view after selection changes.
    public bool AutoScrollSelectionIntoView {
        get => GetValue(AutoScrollSelectionIntoViewProperty);
        set => SetValue(AutoScrollSelectionIntoViewProperty, value);
    }

    // If true, title/course-header rows are pinned to the top of the visible sheet while scrolling.
    public bool StickyHeaderEnabled {
        get => GetValue(StickyHeaderEnabledProperty);
        set => SetValue(StickyHeaderEnabledProperty, value);
    }

#if !PORTING
    // TODO: CustomSymbolText.
#endif


    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DescriptionDataProperty && drawingView is not null) {
            DescriptionDataUpdated();
        }
        else if (change.Property == SelectionProperty && drawingView is not null) {
            UpdateView();
            QueueScrollSelectionIntoView();
        }
        else if (change.Property == BoundsProperty && drawingView is not null) {
            UpdateView();
            QueueScrollSelectionIntoView();
        }
        else if (change.Property == StickyHeaderEnabledProperty && drawingView is not null) {
            drawingView.InvalidateSurface();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.DataContext is DescriptionViewerViewModel vm) {
            if (vm.SymbolDB != null) {
                // Create the renderer.
                symbolDB = vm.SymbolDB;
                renderer = new DescriptionRenderer(vm.SymbolDB);
                renderer.Margin = margin;
                renderer.DescriptionKind = DescriptionKind.Symbols;     // control always shows symbols.
            }
        }
    }

    // Called when DescriptionData updates.
    private void DescriptionDataUpdated()
    {
        if (Selection != null) {
            if (DescriptionData == null || DescriptionData.Description == null) {
                Selection = null;
            }
            else {
                int maxLine = DescriptionData.Description.Length - 1;
                if (Selection.FirstLine > maxLine || Selection.LastLine > maxLine) {
                    Selection = null;
                }
            }
        }

        UpdateView();
    }

    // The mouse was clicked on the description.
    private void DrawingView_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (renderer == null)
            return;

        if (IsReadOnly) {
            PointerPoint readOnlyPointerPoint = e.GetCurrentPoint(drawingView);
            if (!readOnlyPointerPoint.Properties.IsLeftButtonPressed)
                return;

            readOnlyTapActive = true;
            readOnlyTapPointer = e.Pointer;
            readOnlyTapStartPosition = readOnlyPointerPoint.Position;
            return;
        }

        PointerPoint pointerPoint = drawingView.GetPointerPoint(e);

        HitTestResult hitTest = renderer.HitTest(Conv.ToPointF(pointerPoint.Position));
        if (hitTest.firstLine < 0)
            return;             // clicked outside the description.

        bool alreadySelected = (Selection != null && hitTest.firstLine == Selection.FirstLine);

        if (!alreadySelected) {
            // Move the selected line.
            Selection = new SelectedLines(hitTest.firstLine, hitTest.lastLine);
        }

        PointerUpdateKind whichButton = pointerPoint.Properties.PointerUpdateKind;

        // If the left-click the selected line, or right-click anywhere, then possibly show a popup menu.
        if ((whichButton == PointerUpdateKind.RightButtonPressed || alreadySelected) && hitTest.kind != HitTestKind.None) {
            // Clicked on the selected line, in a potentially interesting place. Show a menu (maybe).
            PopupMenu(hitTest);
        }
    }

    // The pointer moved on the description.
    private void DrawingView_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!readOnlyTapActive || readOnlyTapPointer != e.Pointer)
            return;

        Avalonia.Point currentPosition = e.GetCurrentPoint(drawingView).Position;
        double deltaX = currentPosition.X - readOnlyTapStartPosition.X;
        double deltaY = currentPosition.Y - readOnlyTapStartPosition.Y;
        if (Math.Sqrt(deltaX * deltaX + deltaY * deltaY) > tapSlop) {
            readOnlyTapActive = false;
            readOnlyTapPointer = null;
        }
    }

    // The pointer was released on the description.
    private void DrawingView_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!readOnlyTapActive || readOnlyTapPointer != e.Pointer)
            return;

        readOnlyTapActive = false;
        readOnlyTapPointer = null;

        HitTestResult hitTest = HitTestPointer(e);
        if (hitTest.firstLine < 0)
            return;

        if (hitTest.kind == HitTestKind.Header && hitTest.box == 0) {
            ShowCourseNameTapVisual(hitTest);
            CourseNameTapped?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (IsSelectableCourseLine(hitTest.kind)) {
            bool alreadySelected = (Selection != null && hitTest.firstLine == Selection.FirstLine && hitTest.lastLine == Selection.LastLine);
            if (!alreadySelected) {
                Selection = new SelectedLines(hitTest.firstLine, hitTest.lastLine);
            }

            CourseObjectLineTapped?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    // Pointer capture was lost while considering a read-only tap.
    private void DrawingView_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        readOnlyTapActive = false;
        readOnlyTapPointer = null;
    }

    // Calculates the content area inside a popup button cell in physical pixels.
    // Uses the CELLSIZE and BUTTON_CHROME_PER_SIDE constants from DescriptionPopup,
    // and does the subtraction in physical pixel space with AwayFromZero rounding
    // to match Avalonia's layout rounding (LayoutHelper.RoundLayoutValue).
    private int MeasureCellContentSize()
    {
        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

        int physicalCell = (int)Math.Round(DescriptionPopup.CELLSIZE * scaling, MidpointRounding.AwayFromZero);
        int physicalPerSide = (int)Math.Round(DescriptionPopup.BUTTON_CHROME_PER_SIDE * scaling, MidpointRounding.AwayFromZero);
        int pixelSize = physicalCell - 2 * physicalPerSide;
        return pixelSize;
    }

    private void PopupMenu(HitTestResult hitTest)
    {
        if (renderer == null || symbolDB == null || DataContext == null)
            return;

        DescriptionViewerViewModel? vm = DataContext as DescriptionViewerViewModel;
        if (vm == null)
            return;

        int cellContentPixelSize = MeasureCellContentSize();

        // Get the information to configure the popup menu, or null if no popup menu should be shown.
        DescriptionPopupViewModel? popupViewModel = vm.GetPopupMenu(hitTest, renderer, cellContentPixelSize);
        if (popupViewModel == null) 
            return;

        Avalonia.Point popupMenuLocation = new Avalonia.Point(hitTest.rect.Left + renderer.CellSize * 0.5F,
                                                              hitTest.rect.Top + renderer.CellSize * 0.75F);
        popupMenuLocation -= drawingView.Offset;

        DescriptionPopup descriptionPopup = new() {
            DataContext = popupViewModel
        };

        flyout = new Flyout() {
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            HorizontalOffset = popupMenuLocation.X,
            VerticalOffset = popupMenuLocation.Y,
            FlyoutPresenterTheme = new ControlTheme(typeof(FlyoutPresenter)) {
                BasedOn = (ControlTheme)this.FindResource(typeof(FlyoutPresenter))!,
                Setters = { new Setter(FlyoutPresenter.PaddingProperty, new Thickness(3)), 
                            new Setter(FlyoutPresenter.BackgroundProperty, new SolidColorBrush(Avalonia.Media.Color.FromRgb(0xFB, 0xF8, 0xED))) }
            },
            Content = descriptionPopup
        };

        descriptionPopup.PopupItemSelected += DescriptionPopup_PopupItemSelected;
        flyout.Closed += Flyout_Closed;
        flyout.ShowAt(drawingView);
    }

    // The flyout closed. Don't track it anymore.
    private void Flyout_Closed(object? sender, EventArgs e)
    {
        flyout = null;
    }

    // The popup selected an item or modified text.
    // Close the flyout, and invoke a command to make the change.
    private void DescriptionPopup_PopupItemSelected(object? sender, PopupItemSelectedEventArgs e)
    {
        flyout?.Hide();
        flyout = null;

        object? newValue = e.NewSymbol != null ? (object)e.NewSymbol : e.NewText;
        DescriptionChangeCommandData data = new DescriptionChangeCommandData(
            e.DescriptionChangeKind, e.ChangedLine, e.ChangedBox, newValue);

        if (DescriptionChangeCommand != null && DescriptionChangeCommand.CanExecute(data)) {
            DescriptionChangeCommand.Execute(data);
        }
    }



    // Called when something requires the view to be redrawn.
    private void UpdateView()
    {
        if (renderer != null && drawingView  != null && DescriptionData != null) { 
            Avalonia.Size size = Bounds.Size;
            float boxSize = Math.Max(minCellSize, (float) (size.Width - (margin * 2)) / 8F);

            if (DescriptionData.Description != null) {
                renderer.Description = DescriptionData.Description;
            }
            else {
                renderer.Description = new DescriptionLine[0];
            }

            renderer.CellSize = boxSize;
            SizeF descriptionSize = renderer.Measure();
            drawingView.LogicalExtent = Conv.ToAvSize(descriptionSize);

            drawingView.InvalidateSurface();
        }
    }

    // Schedules the selected description line to be visible after layout and
    // drawing extents have caught up with the selection change.
    private void QueueScrollSelectionIntoView()
    {
        if (!AutoScrollSelectionIntoView) {
            return;
        }

        Dispatcher.UIThread.Post(ScrollSelectionIntoView);
    }

    // Scrolls the selected line into view if there is a valid renderer and selection.
    private void ScrollSelectionIntoView()
    {
        if (renderer == null || drawingView == null || Selection == null ||
            DescriptionData == null || DescriptionData.Description == null) {
            return;
        }

        if (Selection.FirstLine < 0 || Selection.LastLine < 0 ||
            Selection.FirstLine >= DescriptionData.Description.Length ||
            Selection.LastLine >= DescriptionData.Description.Length) {
            return;
        }

        RectangleF selectedRect = renderer.LineBounds(Selection.FirstLine, Selection.LastLine);
        double verticalPadding = Math.Max(8.0, renderer.CellSize * 0.6F);
        double stickyHeaderHeight = GetStickyHeaderHeight();
        Avalonia.Rect targetRect = new Avalonia.Rect(
            selectedRect.Left,
            Math.Max(0.0, selectedRect.Top - verticalPadding - stickyHeaderHeight),
            selectedRect.Width,
            selectedRect.Height + 2.0 * verticalPadding + stickyHeaderHeight);

        drawingView.BringIntoView(targetRect);
    }

    private void DrawingView_Paint(object? sender, SkiaScrollableDrawingView.PaintEventArgs e)
    {
        RectangleF clipRectangle = Conv.ToRectangleF(e.LogicalViewPort);
        e.Canvas.Clear(SKColors.White);

        if (renderer != null && DescriptionData != null) {
            using (Skia_GraphicsTarget grTarget = new Skia_GraphicsTarget(e.Canvas)) {
                renderer.Description = DescriptionData.Description;

                grTarget.PushAntiAliasing(true);
                DrawSelection(grTarget, clipRectangle);
                DrawCourseNameTapVisual(grTarget, clipRectangle);
                renderer.RenderToGraphics(grTarget, clipRectangle);
                DrawStickyHeader(grTarget, e);
                grTarget.PopAntiAliasing();
            }
        }
    }

    private void DrawSelection(IGraphicsTarget grTarget, RectangleF clipRectangle)
    {
        if (renderer != null && Selection != null && DescriptionData != null && DescriptionData.Description != null &&
            Selection.FirstLine >= 0 && Selection.LastLine >= 0 &&
            Selection.FirstLine < DescriptionData.Description.Length && Selection.LastLine < DescriptionData.Description.Length) 
        {
            if (StickyHeaderEnabled && !IsSelectableCourseLine(DescriptionData.Description[Selection.FirstLine].kind)) {
                return;
            }

            RectangleF selectedRect = (renderer.LineBounds(Selection.FirstLine, Selection.LastLine));
            if (selectedRect.IntersectsWith(clipRectangle)) {
                object selectionBrush = new object();
                grTarget.CreateSolidBrush(selectionBrush, CmykColor.FromColor(System.Drawing.Color.Yellow));
                grTarget.FillRectangle(selectionBrush, selectedRect);
            }
        }
    }

    // Shows a short local visual response on the course-name cell without changing selection.
    private void ShowCourseNameTapVisual(HitTestResult hitTest)
    {
        courseNameTapVisualLine = hitTest.firstLine;
        courseNameTapVisualActive = true;
        drawingView.InvalidateSurface();

        if (courseNameTapVisualTimer == null) {
            courseNameTapVisualTimer = new DispatcherTimer {
                Interval = TimeSpan.FromMilliseconds(courseNameTapVisualDurationMilliseconds)
            };
            courseNameTapVisualTimer.Tick += CourseNameTapVisualTimer_Tick;
        }

        courseNameTapVisualTimer.Stop();
        courseNameTapVisualTimer.Start();
    }

    // Clears the transient course-name cell visual response.
    private void CourseNameTapVisualTimer_Tick(object? sender, EventArgs e)
    {
        courseNameTapVisualTimer?.Stop();
        courseNameTapVisualActive = false;
        courseNameTapVisualLine = -1;
        drawingView.InvalidateSurface();
    }

    // Draws the course-name tap visual in normal scrolled description coordinates.
    private void DrawCourseNameTapVisual(IGraphicsTarget grTarget, RectangleF clipRectangle)
    {
        if (!courseNameTapVisualActive || renderer == null || DescriptionData == null ||
            DescriptionData.Description == null || courseNameTapVisualLine < 0 ||
            courseNameTapVisualLine >= DescriptionData.Description.Length) {
            return;
        }

        RectangleF visualRect = CourseNameTapVisualRectangle(courseNameTapVisualLine);
        if (!visualRect.IntersectsWith(clipRectangle)) {
            return;
        }

        DrawCourseNameTapVisualRectangle(grTarget, visualRect);
    }

    // Draws the course-name tap visual for a line shown in the sticky header overlay.
    private void DrawStickyCourseNameTapVisual(IGraphicsTarget grTarget, StickyHeaderLayout stickyHeader, double viewportTop)
    {
        if (!courseNameTapVisualActive || renderer == null || courseNameTapVisualLine < stickyHeader.StartLine ||
            courseNameTapVisualLine >= stickyHeader.StartLine + stickyHeader.Count) {
            return;
        }

        RectangleF visualRect = CourseNameTapVisualRectangle(courseNameTapVisualLine);
        visualRect.Offset(0.0F, (float)(viewportTop - stickyHeader.StartLine * renderer.CellSize));
        DrawCourseNameTapVisualRectangle(grTarget, visualRect);
    }

    // Gets the course-name cell rectangle for a description line in normal description coordinates.
    private RectangleF CourseNameTapVisualRectangle(int line)
    {
        float cellSize = renderer!.CellSize;
        return new RectangleF(margin, margin + line * cellSize, 3.0F * cellSize, cellSize);
    }

    // Draws the selected-course-name visual rectangle.
    private static void DrawCourseNameTapVisualRectangle(IGraphicsTarget grTarget, RectangleF visualRect)
    {
        object fillBrush = new object();
        object borderPen = new object();
        grTarget.CreateSolidBrush(fillBrush, CmykColor.FromColor(System.Drawing.Color.FromArgb(232, 239, 224)));
        grTarget.CreatePen(borderPen, CmykColor.FromColor(System.Drawing.Color.FromArgb(104, 126, 82)), 1.25F,
                           LineCapMode.Flat, LineJoinMode.Miter, 4.0F);
        grTarget.FillRectangle(fillBrush, visualRect);
        grTarget.DrawRectangle(borderPen, visualRect);
    }

    // Draws the pinned title/course-header rows over the scrolled description body.
    private void DrawStickyHeader(IGraphicsTarget grTarget, SkiaScrollableDrawingView.PaintEventArgs e)
    {
        StickyHeaderLayout stickyHeader = GetStickyHeaderLayout();
        if (stickyHeader.Count == 0)
            return;

        if (!double.IsFinite(e.LogicalViewPort.Left) ||
            !double.IsFinite(e.LogicalViewPort.Top) ||
            !double.IsFinite(e.LogicalViewPort.Width) ||
            !double.IsFinite(stickyHeader.Height) ||
            e.LogicalViewPort.Width <= 0.0 ||
            stickyHeader.Height <= 0.0) {
            return;
        }

        object backgroundBrush = new object();
        grTarget.CreateSolidBrush(backgroundBrush, CmykColor.FromColor(System.Drawing.Color.White));
        grTarget.FillRectangle(backgroundBrush, new RectangleF((float)e.LogicalViewPort.Left,
                                                               (float)e.LogicalViewPort.Top,
                                                               (float)e.LogicalViewPort.Width,
                                                               (float)stickyHeader.Height));

        DrawStickyCourseNameTapVisual(grTarget, stickyHeader, e.LogicalViewPort.Top);

        ((IPrintableRectangle)renderer!).Draw(grTarget, 0, (float)e.LogicalViewPort.Top, stickyHeader.StartLine, stickyHeader.Count);
    }

    // Hit-tests a pointer, accounting for a sticky header that is drawn at the top of the viewport.
    private HitTestResult HitTestPointer(PointerEventArgs e)
    {
        PointerPoint localPoint = e.GetCurrentPoint(drawingView);
        StickyHeaderLayout stickyHeader = GetStickyHeaderLayout();
        if (stickyHeader.Count > 0 && localPoint.Position.Y < stickyHeader.Height) {
            PointF point = new PointF((float)(localPoint.Position.X + drawingView.Offset.X),
                                      (float)(localPoint.Position.Y + stickyHeader.StartLine * renderer!.CellSize));
            return renderer!.HitTest(point);
        }

        PointerPoint scrolledPoint = drawingView.GetPointerPoint(e);
        return renderer!.HitTest(Conv.ToPointF(scrolledPoint.Position));
    }

    // Gets the current sticky header height in logical pixels.
    private double GetStickyHeaderHeight()
    {
        return GetStickyHeaderLayout().Height;
    }

    // Determines which header rows should be pinned for the current viewport height.
    private StickyHeaderLayout GetStickyHeaderLayout()
    {
        if (!StickyHeaderEnabled || renderer == null || DescriptionData == null || DescriptionData.Description == null)
            return new StickyHeaderLayout();

        DescriptionLine[] description = DescriptionData.Description;
        int eventLineCount = 0;
        while (eventLineCount < description.Length &&
               (description[eventLineCount].kind == DescriptionLineKind.Title ||
                description[eventLineCount].kind == DescriptionLineKind.SecondaryTitle)) {
            ++eventLineCount;
        }

        int courseInfoLineCount = 0;
        while (eventLineCount + courseInfoLineCount < description.Length &&
               IsCourseInfoLine(description[eventLineCount + courseInfoLineCount].kind)) {
            ++courseInfoLineCount;
        }

        int allHeaderLineCount = eventLineCount + courseInfoLineCount;
        if (allHeaderLineCount == 0)
            return new StickyHeaderLayout();

        double availableHeight = drawingView.Bounds.Height;
        double cellSize = renderer.CellSize;
        if (!double.IsFinite(availableHeight) || availableHeight <= 0.0 ||
            !double.IsFinite(cellSize) || cellSize <= 0.0) {
            return new StickyHeaderLayout();
        }

        double fullHeaderRequiredHeight = margin * 2 + (allHeaderLineCount + 1) * cellSize;
        if (availableHeight >= fullHeaderRequiredHeight) {
            return new StickyHeaderLayout(0, allHeaderLineCount, margin * 2 + allHeaderLineCount * cellSize);
        }

        double courseInfoRequiredHeight = margin * 2 + (courseInfoLineCount + 1) * cellSize;
        if (courseInfoLineCount > 0 && availableHeight >= courseInfoRequiredHeight) {
            return new StickyHeaderLayout(eventLineCount, courseInfoLineCount, margin * 2 + courseInfoLineCount * cellSize);
        }

        return new StickyHeaderLayout();
    }

    // Returns true for description rows that select map/course objects.
    private static bool IsSelectableCourseLine(HitTestKind hitTestKind)
    {
        return hitTestKind == HitTestKind.NormalBox ||
               hitTestKind == HitTestKind.NormalText ||
               hitTestKind == HitTestKind.Directive ||
               hitTestKind == HitTestKind.DirectiveText;
    }

    // Returns true for description rows that select map/course objects.
    private static bool IsSelectableCourseLine(DescriptionLineKind lineKind)
    {
        return lineKind == DescriptionLineKind.Normal ||
               lineKind == DescriptionLineKind.Directive;
    }

    // Returns true for the course information header line.
    private static bool IsCourseInfoLine(DescriptionLineKind lineKind)
    {
        return lineKind == DescriptionLineKind.Header2Box ||
               lineKind == DescriptionLineKind.Header3Box;
    }

    private readonly struct StickyHeaderLayout
    {
        public readonly int StartLine;
        public readonly int Count;
        public readonly double Height;

        public StickyHeaderLayout(int startLine, int count, double height)
        {
            StartLine = startLine;
            Count = count;
            Height = height;
        }
    }
}




