using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace AvUtil
{
    // Pans and zooms a drawing. This displays an IAvaloniaDrawing that applies a pan and zoom transform to it.
    public class PanAndZoom : Control, ICustomHitTest
    {
        IAvaloniaDrawing? drawing;

        // Defines what part of the map we are viewing.
        private Point centerPoint = new Point(0, 0);			// center point in world coordinates.
        private float zoom = 1.0F;							    // zoom, 1.0 == approx real world size.
        private float bearingUpDegrees = 0.0F;                  // map bearing shown toward the top of the screen.
        private Rect viewport;							        // visible area in world coordinates
        private readonly float pixelPerMm;						// number of pixel/mm on this display
        private Matrix xformWorldToLogPixel;					// transformation world->logical pixel coord
        private Matrix xformLogPixelToWorld;				    // transformation logical pixel->world coord
        private Matrix xformWorldToPhysPixel;					// transformation world->physical pixel coord
        private Matrix xformPhysPixelToWorld;				    // transformation physical pixel->world coord

        private float minZoom = 0.1F, maxZoom = 100F;           // limits of zoom.

        bool panningInProgress = false;					        // Are we panning the map around by holding a button down?
        MouseButton endPanningButton;                           // Which mouse button ends panning.
        Point lastPanScrollPoint;								// last point we panned to, in logical pixels

        private readonly Dictionary<IPointer, Point> activeTouchPoints = new Dictionary<IPointer, Point>();
        private IPointer? touchPrimaryMousePointer;
        private bool pinchInProgress = false;
        private bool suppressTouchInput = false;
        private float pinchStartZoom = 1.0F;
        private double pinchStartDistance = 1.0;
        private Point pinchWorldAtCenter;

        // This event reports basic mouse activity (down/move/up) in both logical pixel coordinates and world coordinates. 
        public static readonly RoutedEvent<BasicMouseEventArgs> BasicMouseActivityEvent =
            RoutedEvent.Register<PanAndZoom, BasicMouseEventArgs>(
                name: nameof(BasicMouseActivity),
                routingStrategy: RoutingStrategies.Direct);

        // This event reports when the viewport changes -- zooming, resizing, etc. 
        public static readonly RoutedEvent<ViewportChangedEventArgs> ViewportChangedEvent =
            RoutedEvent.Register<PanAndZoom, ViewportChangedEventArgs>(
                name: nameof(ViewportChanged),
                routingStrategy: RoutingStrategies.Direct);

        // The zoom factor.
        public static readonly DirectProperty<PanAndZoom, float> ZoomFactorProperty =
        AvaloniaProperty.RegisterDirect<PanAndZoom, float>(
            nameof(ZoomFactor),
            getter: o => o.ZoomFactor,
            setter: (o, value) => o.ZoomFactor = value);

        public static readonly DirectProperty<PanAndZoom, float> BearingUpDegreesProperty =
        AvaloniaProperty.RegisterDirect<PanAndZoom, float>(
            nameof(BearingUpDegrees),
            getter: o => o.BearingUpDegrees,
            setter: (o, value) => o.BearingUpDegrees = value);

        public PanAndZoom()
        {
            pixelPerMm = 96 / 25.4F;  // 96 pixels is the standard DPI, which is what is used everywhere in Avalonia.
            xformLogPixelToWorld = new Matrix();
            xformWorldToLogPixel = new Matrix();


            this.IsHitTestVisible = true;
        }

        // The drawing that we are drawing and panning/zooming over.
        public IAvaloniaDrawing? Drawing {
            get { return drawing; }
            set {
                if (drawing != value) {
                    if (drawing != null)
                        drawing.DrawingChanged -= Drawing_NewDrawingAvailable;

                    drawing = value;

                    if (drawing != null)
                        drawing.DrawingChanged += Drawing_NewDrawingAvailable;

                    ViewportHasChanged();
                }
            }
        }

        // Get or set the world coordinates of the centerpoint of the view.
        // Setting this causes the view to pan.
        public Point CenterPoint {
            get { return centerPoint; }
            set {
                if (centerPoint != value) {
                    //centerPoint = ConstrainCenterPoint(value, viewport.Size, GetScrollBounds());
                    centerPoint = value;
                    ViewportHasChanged();
                }
            }
        }

        // Get the viewable rectangle in world coordinates.
        public Rect Viewport {             
            get { return viewport; }
        }

        public float PixelSize {
            get {
                return PixelToWorldDistance(1.0F);
            }
        }

        public float ZoomFactor {
            get { return zoom; }
            set {
                // clamp zoom to a reasonable value.
                if (value < minZoom)
                    value = minZoom;
                if (value > maxZoom)
                    value = maxZoom;

                if (zoom != value) {
                    SetAndRaise(ZoomFactorProperty, ref zoom, value);
                    ViewportHasChanged();
                }
            }
        }

        public float BearingUpDegrees {
            get { return bearingUpDegrees; }
            set {
                value = NormalizeBearing(value);

                if (Math.Abs(bearingUpDegrees - value) > 0.01F) {
                    SetAndRaise(BearingUpDegreesProperty, ref bearingUpDegrees, value);
                    ViewportHasChanged();
                }
            }
        }

        public event EventHandler<BasicMouseEventArgs> BasicMouseActivity {
            add => AddHandler(BasicMouseActivityEvent, value);
            remove => RemoveHandler(BasicMouseActivityEvent, value);
        }

        public event EventHandler<ViewportChangedEventArgs> ViewportChanged {
            add => AddHandler(ViewportChangedEvent, value);
            remove => RemoveHandler(ViewportChangedEvent, value);
        }


        int renderNumber = 0;

        public override void Render(DrawingContext context)
        {
            Rect bounds = new Rect(Bounds.Size);  // Bounds in my coordinates, starting at 0,0

            if (drawing != null) {
                ++renderNumber;
                //Debug.WriteLine($"Beginning Pan/Zoom Render {renderNumber}");

                Stopwatch watch = new Stopwatch();
                watch.Start();

                PixelSize pixelSize = WorldRectToPhysicalPixelSize(viewport);

                using (context.PushTransform(xformWorldToLogPixel)) {
                    drawing.Draw(context, viewport, pixelSize, xformWorldToPhysPixel);
                }

                watch.Stop();

                //Debug.WriteLine($"Ending Pan/Zoom Render {renderNumber} {watch.ElapsedMilliseconds}ms");

            }
            else {
                context.FillRectangle(Brushes.White, bounds);
            }
        }

        private void Drawing_NewDrawingAvailable(object? sender, EventArgs e)
        {
            //Debug.WriteLine("New Drawing Available");
            InvalidateVisual();
        }


        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            ViewportHasChanged();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);

            PointerPoint pointer = e.GetCurrentPoint(this);
            if (HandleTouchPressed(e, pointer)) {
                return;
            }

            PointerPointProperties props = pointer.Properties;
            MouseButton mouseButton = props.PointerUpdateKind.GetMouseButton();

            Point worldPos = PixelToWorld(pointer.Position);

            //Debug.WriteLine("Pointer Pressed " + props.PointerUpdateKind + $" logpixel({pointer.Position.X},{pointer.Position.Y}) world({worldPos.X},{worldPos.Y})");

            BasicMouseEventArgs eventArgs = new BasicMouseEventArgs(BasicMouseActivityEvent, this, mouseButton, BasicMouseAction.Down, pointer.Position, worldPos, e.Timestamp);
            RaiseEvent(eventArgs);

            if (pointer.Pointer.Type == PointerType.Touch) {
                touchPrimaryMousePointer = pointer.Pointer;
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);

            PointerPoint pointer = e.GetCurrentPoint(this);
            if (HandleTouchReleased(e, pointer)) {
                return;
            }

            PointerPointProperties props = pointer.Properties;
            MouseButton mouseButton = props.PointerUpdateKind.GetMouseButton();

            Point worldPos = PixelToWorld(pointer.Position);

            //Debug.WriteLine("Pointer Released " + props.PointerUpdateKind + $" logpixel({pointer.Position.X},{pointer.Position.Y}) world({worldPos.X},{worldPos.Y})");

            if (panningInProgress && mouseButton == endPanningButton) {
                EndPanning(pointer.Position);
            }
            else {
                BasicMouseEventArgs eventArgs = new BasicMouseEventArgs(BasicMouseActivityEvent, this, mouseButton, BasicMouseAction.Up, pointer.Position, worldPos, e.Timestamp);
                RaiseEvent(eventArgs);
            }

            if (pointer.Pointer.Type == PointerType.Touch) {
                touchPrimaryMousePointer = null;
            }
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            base.OnPointerEntered(e);

            PointerPoint pointer = e.GetCurrentPoint(this);
            Point worldPos = PixelToWorld(pointer.Position);
            BasicMouseEventArgs eventArgs = new BasicMouseEventArgs(BasicMouseActivityEvent, this, MouseButton.None, BasicMouseAction.Enter, pointer.Position, worldPos, e.Timestamp);
            RaiseEvent(eventArgs);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);

            PointerPoint pointer = e.GetCurrentPoint(this);
            BasicMouseEventArgs eventArgs = new BasicMouseEventArgs(BasicMouseActivityEvent, this, MouseButton.None, BasicMouseAction.Leave, new Point(), new Point(), e.Timestamp);
            RaiseEvent(eventArgs);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);

            PointerPoint pointer = e.GetCurrentPoint(this);
            if (HandleTouchMoved(e, pointer)) {
                return;
            }

            PointerPointProperties props = pointer.Properties;
            Point worldPos = PixelToWorld(pointer.Position);

            if (panningInProgress) {
                PanMove(pointer.Position);
            }
            else {
                BasicMouseEventArgs eventArgs = new BasicMouseEventArgs(BasicMouseActivityEvent, this, MouseButton.None, BasicMouseAction.Move, pointer.Position, worldPos, e.Timestamp);
                RaiseEvent(eventArgs);
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            const double zoomChange = 1.1892;  // The four root of 2. So four scrolls zooms by 2x.

            base.OnPointerWheelChanged(e);

            // Retrieve the delta of the wheel. 1 is a single wheel notch (not 120 like WinForms)
            double delta = e.Delta.Y;

            // Determine the point to zoom around.
            Avalonia.Rect rect = new Rect(this.Bounds.Size);  // local coordinates.
            Point zoomPtPixel, zoomPtWorld;

            Point pt = e.GetPosition(this);
            if (rect.Contains(pt))
                zoomPtPixel = pt;
            else
                return;

            zoomPtWorld = PixelToWorld(zoomPtPixel);

            // Determine the new zoom factor.
            double zoomAmount = Math.Pow(zoomChange, Math.Abs(delta));
            float newZoom;
            if (delta > 0) {
                newZoom = ZoomFactor * (float)zoomAmount;
            }
            else {
                newZoom = ZoomFactor / (float)zoomAmount;
            }

            ZoomAroundPoint(zoomPtWorld, newZoom);

            // Mark the event as handled
            e.Handled = true;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);

            if (e.Pointer.Type == PointerType.Touch && activeTouchPoints.ContainsKey(e.Pointer)) {
                if (ReferenceEquals(touchPrimaryMousePointer, e.Pointer)) {
                    CancelTouchMouseAction(0);
                }

                activeTouchPoints.Remove(e.Pointer);
                if (activeTouchPoints.Count < 2) {
                    pinchInProgress = false;
                }
                if (activeTouchPoints.Count == 0) {
                    suppressTouchInput = false;
                    touchPrimaryMousePointer = null;
                }
            }
        }

        /// <summary>
        /// Tracks a touch press and starts pinch zooming as soon as two touches are active.
        /// </summary>
        /// <param name="e">The pointer press details.</param>
        /// <param name="pointer">The current pointer point.</param>
        /// <returns>True if the touch path handled the event.</returns>
        private bool HandleTouchPressed(PointerPressedEventArgs e, PointerPoint pointer)
        {
            if (pointer.Pointer.Type != PointerType.Touch) {
                return false;
            }

            activeTouchPoints[pointer.Pointer] = pointer.Position;
            pointer.Pointer.Capture(this);

            if (suppressTouchInput || activeTouchPoints.Count >= 2) {
                BeginPinch(e.Timestamp);
                e.PreventGestureRecognition();
                e.Handled = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Updates active touch positions and applies pinch zooming when appropriate.
        /// </summary>
        /// <param name="e">The pointer move details.</param>
        /// <param name="pointer">The current pointer point.</param>
        /// <returns>True if the touch path handled the event.</returns>
        private bool HandleTouchMoved(PointerEventArgs e, PointerPoint pointer)
        {
            if (pointer.Pointer.Type != PointerType.Touch || !activeTouchPoints.ContainsKey(pointer.Pointer)) {
                return false;
            }

            activeTouchPoints[pointer.Pointer] = pointer.Position;

            if (pinchInProgress) {
                UpdatePinchZoom();
                e.PreventGestureRecognition();
                e.Handled = true;
                return true;
            }

            if (suppressTouchInput || activeTouchPoints.Count >= 2) {
                BeginPinch(e.Timestamp);
                e.PreventGestureRecognition();
                e.Handled = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Removes touch contacts and suppresses normal mouse-up synthesis after a pinch.
        /// </summary>
        /// <param name="e">The pointer release details.</param>
        /// <param name="pointer">The current pointer point.</param>
        /// <returns>True if the touch path handled the event.</returns>
        private bool HandleTouchReleased(PointerReleasedEventArgs e, PointerPoint pointer)
        {
            if (pointer.Pointer.Type != PointerType.Touch || !activeTouchPoints.ContainsKey(pointer.Pointer)) {
                return false;
            }

            bool handledAsTouchGesture = pinchInProgress || suppressTouchInput || activeTouchPoints.Count >= 2;
            RemoveTouchPointer(pointer.Pointer);

            if (handledAsTouchGesture) {
                e.PreventGestureRecognition();
                e.Handled = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Removes a tracked touch contact and resets touch state after the last contact ends.
        /// </summary>
        /// <param name="pointer">The touch pointer to remove.</param>
        private void RemoveTouchPointer(IPointer pointer)
        {
            activeTouchPoints.Remove(pointer);

            if (ReferenceEquals(pointer.Captured, this)) {
                pointer.Capture(null);
            }

            if (activeTouchPoints.Count < 2) {
                pinchInProgress = false;
            }

            if (activeTouchPoints.Count == 0) {
                suppressTouchInput = false;
                touchPrimaryMousePointer = null;
            }
        }

        /// <summary>
        /// Starts or restarts a pinch gesture from the first two active touch contacts.
        /// </summary>
        /// <param name="timestamp">The current event timestamp.</param>
        private void BeginPinch(ulong timestamp)
        {
            Point firstTouch;
            Point secondTouch;
            double distance;

            CancelTouchMouseAction(timestamp);
            suppressTouchInput = true;

            if (!TryGetTwoTouchPoints(out firstTouch, out secondTouch)) {
                return;
            }

            distance = TouchDistance(firstTouch, secondTouch);
            if (distance < 2.0) {
                return;
            }

            pinchInProgress = true;
            pinchStartDistance = distance;
            pinchStartZoom = ZoomFactor;
            pinchWorldAtCenter = PixelToWorld(TouchMidpoint(firstTouch, secondTouch));
        }

        /// <summary>
        /// Cancels any mouse-style interaction that started before the pinch was recognized.
        /// </summary>
        /// <param name="timestamp">The current event timestamp.</param>
        private void CancelTouchMouseAction(ulong timestamp)
        {
            if (touchPrimaryMousePointer == null && !panningInProgress) {
                return;
            }

            panningInProgress = false;
            touchPrimaryMousePointer = null;

            BasicMouseEventArgs eventArgs = new BasicMouseEventArgs(BasicMouseActivityEvent, this, MouseButton.Left, BasicMouseAction.Cancel, new Point(), new Point(), timestamp);
            RaiseEvent(eventArgs);
        }

        /// <summary>
        /// Applies the current pinch span and focus point to the viewport.
        /// </summary>
        private void UpdatePinchZoom()
        {
            Point firstTouch;
            Point secondTouch;

            if (!TryGetTwoTouchPoints(out firstTouch, out secondTouch)) {
                return;
            }

            double distance = TouchDistance(firstTouch, secondTouch);
            if (distance < 2.0 || pinchStartDistance < 2.0) {
                return;
            }

            float newZoom = pinchStartZoom * (float)(distance / pinchStartDistance);
            Point centerPixel = TouchMidpoint(firstTouch, secondTouch);

            ZoomFactor = newZoom;

            Point currentWorldAtCenter = PixelToWorld(centerPixel);
            CenterPoint = new Point(CenterPoint.X + pinchWorldAtCenter.X - currentWorldAtCenter.X,
                                    CenterPoint.Y + pinchWorldAtCenter.Y - currentWorldAtCenter.Y);
        }

        /// <summary>
        /// Gets the first two tracked touch locations.
        /// </summary>
        /// <param name="firstTouch">The first touch location.</param>
        /// <param name="secondTouch">The second touch location.</param>
        /// <returns>True if two touch locations are available.</returns>
        private bool TryGetTwoTouchPoints(out Point firstTouch, out Point secondTouch)
        {
            int index = 0;
            firstTouch = new Point();
            secondTouch = new Point();

            foreach (KeyValuePair<IPointer, Point> entry in activeTouchPoints) {
                if (index == 0) {
                    firstTouch = entry.Value;
                }
                else {
                    secondTouch = entry.Value;
                    return true;
                }

                ++index;
            }

            return false;
        }

        /// <summary>
        /// Calculates the logical-pixel distance between two touch locations.
        /// </summary>
        /// <param name="firstTouch">The first touch location.</param>
        /// <param name="secondTouch">The second touch location.</param>
        /// <returns>The distance between the touch locations.</returns>
        private static double TouchDistance(Point firstTouch, Point secondTouch)
        {
            double dx = firstTouch.X - secondTouch.X;
            double dy = firstTouch.Y - secondTouch.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Calculates the midpoint between two touch locations.
        /// </summary>
        /// <param name="firstTouch">The first touch location.</param>
        /// <param name="secondTouch">The second touch location.</param>
        /// <returns>The midpoint between the touch locations.</returns>
        private static Point TouchMidpoint(Point firstTouch, Point secondTouch)
        {
            return new Point((firstTouch.X + secondTouch.X) / 2.0, (firstTouch.Y + secondTouch.Y) / 2.0);
        }

        float ScaleFactor {
            get { return pixelPerMm * zoom; }
        }

        // Normalizes a bearing to the range [0, 360).
        private static float NormalizeBearing(float bearing)
        {
            bearing %= 360.0F;
            if (bearing < 0) {
                bearing += 360.0F;
            }

            return bearing;
        }

        void CalculateWorldTransform()
        {
            double layoutScale = LayoutHelper.GetLayoutScale(this);  // ratio between logical and physical pixels.

            // Get size, midpoint of the window .
            Size sizeInPixels = this.Bounds.Size;  
            Point midpoint = new Point(sizeInPixels.Width / 2.0F, sizeInPixels.Height / 2.0F);

            // Calculate the world->window transform.
            float scaleFactor = ScaleFactor;
            double bearingRadians = bearingUpDegrees * Math.PI / 180.0;
            xformWorldToLogPixel = Matrix.CreateTranslation(-centerPoint.X, -centerPoint.Y) * 
                                Matrix.CreateRotation(bearingRadians) *
                                Matrix.CreateScale(scaleFactor, -scaleFactor) * 
                                Matrix.CreateTranslation(midpoint.X, midpoint.Y);

            // Invert it to get the window->world transform.
            xformLogPixelToWorld = xformWorldToLogPixel.Invert();

            // Calculate the world->physical pixels transform.
            xformWorldToPhysPixel = Matrix.CreateTranslation(-centerPoint.X, -centerPoint.Y) *
                                Matrix.CreateRotation(bearingRadians) *
                                Matrix.CreateScale(scaleFactor * layoutScale, -scaleFactor * layoutScale) *
                                Matrix.CreateTranslation(midpoint.X * layoutScale, midpoint.Y * layoutScale);

            // Invert it to get the physical pixel->world transform.
            xformPhysPixelToWorld = xformWorldToPhysPixel.Invert();

            // Calculate the viewport in world coordinates.
            viewport = TransformRectangleBounds(
                xformLogPixelToWorld,
                new Rect(0.0, 0.0, sizeInPixels.Width, sizeInPixels.Height));
        }

        // Transforms a rectangle and returns the axis-aligned bounds of its corners.
        private static Rect TransformRectangleBounds(Matrix transform, Rect rectangle)
        {
            Point topLeft = transform.Transform(new Point(rectangle.Left, rectangle.Top));
            Point topRight = transform.Transform(new Point(rectangle.Right, rectangle.Top));
            Point bottomLeft = transform.Transform(new Point(rectangle.Left, rectangle.Bottom));
            Point bottomRight = transform.Transform(new Point(rectangle.Right, rectangle.Bottom));

            double left = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
            double right = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
            double top = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
            double bottom = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));

            return new Rect(left, top, right - left, bottom - top);
        }

        // Calculates the physical-pixel size of a world rectangle after the current transform.
        private PixelSize WorldRectToPhysicalPixelSize(Rect worldRectangle)
        {
            Point topLeft = xformWorldToPhysPixel.Transform(new Point(worldRectangle.Left, worldRectangle.Top));
            Point topRight = xformWorldToPhysPixel.Transform(new Point(worldRectangle.Right, worldRectangle.Top));
            Point bottomLeft = xformWorldToPhysPixel.Transform(new Point(worldRectangle.Left, worldRectangle.Bottom));

            int width = Math.Max(1, (int)Math.Ceiling(Distance(topLeft, topRight)));
            int height = Math.Max(1, (int)Math.Ceiling(Distance(topLeft, bottomLeft)));

            return new PixelSize(width, height);
        }

        // Returns the distance between two points.
        private static double Distance(Point first, Point second)
        {
            double dx = first.X - second.X;
            double dy = first.Y - second.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        // Transform rectangle from world to pixel coordinates.
        public Rect WorldToPixel(Rect rectWorld)
        {
            return TransformRectangleBounds(xformWorldToLogPixel, rectWorld);
        }

        // Transform rectangle from pixel to world coordinates. 
        public Rect PixelToWorld(Rect rectPixel)
        {
            return TransformRectangleBounds(xformLogPixelToWorld, rectPixel);
        }

        // Transform one point from world to pixel coordinates. 
        public Point WorldToPixel(Point ptWorld)
        {
            return xformWorldToLogPixel.Transform(ptWorld);
        }

        // Transform one point from pixel to world coordinates. 
        public Point PixelToWorld(Point ptPixel)
        {
            return xformLogPixelToWorld.Transform(ptPixel);
        }

        // Transform distance from world to pixel coordinates. 
        public float WorldToPixelDistance(float distWorld)
        {
            return distWorld * ScaleFactor;
        }

        // Transform distance from pixe to world coordinates. 
        public float PixelToWorldDistance(float distPixel)
        {
            return distPixel / ScaleFactor;
        }

        // Zoom, keeping the given point at the same location in pixel coordinates.
        public void ZoomAroundPoint(Point zoomPtWorld, float newZoom)
        {
            Point zoomPtPixel = WorldToPixel(zoomPtWorld);
            ZoomFactor = newZoom;
            Point zoomPtWorldNew = PixelToWorld(zoomPtPixel);
            Point centerPtWorld = new Point(CenterPoint.X + (zoomPtWorld.X - zoomPtWorldNew.X), CenterPoint.Y + (zoomPtWorld.Y - zoomPtWorldNew.Y));
            CenterPoint = centerPtWorld;
        }

        // Begin panning, which continues until the given mouse button is released.
        // Basic mouse actions (including the move and the up) are not reported until panning ends.
        public void BeginPanning(Point logicalPosition, MouseButton endingButton)
        {
            panningInProgress = true;
            endPanningButton = endingButton;
            lastPanScrollPoint = logicalPosition;
            //this.Cursor = DragCursor;
            //DisableHoverTimer();
        }

        public void EndPanning(Point logicalPosition)
        {
            panningInProgress = false;
            //this.Cursor = Cursors.Default;
        }

        void PanMove(Point pt)
        {
            Debug.Assert(panningInProgress);

            Point worldLastPan = PixelToWorld(lastPanScrollPoint);
            Point worldCurrentPan = PixelToWorld(pt);

            CenterPoint = new Point(centerPoint.X + worldLastPan.X - worldCurrentPan.X, centerPoint.Y + worldLastPan.Y - worldCurrentPan.Y);

            lastPanScrollPoint = pt;
        }

        void ViewportHasChanged()
        {
            CalculateWorldTransform();
            this.InvalidateVisual();

            ViewportChangedEventArgs eventArgs = new ViewportChangedEventArgs(ViewportChangedEvent, this, Viewport, ZoomFactor, PixelSize);
        }

        // Always be hittable, even if we don't draw anything. This is needed to get
        // mouse events on this control.
        bool ICustomHitTest.HitTest(Avalonia.Point point)
        {
            // You have to check bounds, or else you get hit testing outside the control bounds.
            Rect controlBounds = new Rect(Bounds.Size);
            return controlBounds.Contains(point);
        }


        // Types of mouse actions.
        public enum BasicMouseAction
        {
            Down,      // mouse button pressed down
            Move,      // mouse was moved
            Up,        // mouse button released
            Enter,     // mouse entered the control
            Leave,     // mouse left the control
            Cancel     // mouse-style interaction was cancelled by a platform gesture
        }

        // The information sent with a mouse event. 
        // Note that PanUntilReleased is an OUT -- it is set by the handler of the event to begin panning.
        public class BasicMouseEventArgs: RoutedEventArgs
        {
            public BasicMouseEventArgs(RoutedEvent? routedEvent, object? source, MouseButton button, BasicMouseAction action, Point logicalPixelLocation, Point worldLocation, ulong timeStamp)
                : base(routedEvent, source)
            {
                this.Button = button;
                this.BasicAction = action;
                this.LogicalPixelLocation = logicalPixelLocation;
                this.WorldLocation = worldLocation;
                this.TimeStamp = timeStamp;
            }

            public MouseButton Button;              // Not used for a Move action.
            public BasicMouseAction BasicAction;    // Basic mouse action: down/move/up.
            public Point LogicalPixelLocation;      // location in logical pixels in the control
            public Point WorldLocation;             // location in world coordinates in the control.
            public ulong TimeStamp;                 // When the event occured, in milliseconds
        }

        // Information sent with a ViewportChanged event.
        public class ViewportChangedEventArgs : RoutedEventArgs
        {
            public ViewportChangedEventArgs(RoutedEvent? routedEvent, object? source, Rect viewport, float zoomFactor, double pixelSize)
                : base(routedEvent, source)
            {
                this.Viewport = viewport;
                this.ZoomFactor = zoomFactor;
                this.PixelSize = pixelSize;
            }

            public Rect Viewport;     // The new viewport in world coordinates.
            public float ZoomFactor;  // The new zoom factor.
            public double PixelSize;  // The size of a physical pixel in world coordinates.
        }
    }
}
