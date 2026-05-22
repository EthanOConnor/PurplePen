// MainWindow.axaml.cs
//
// Code-behind for the main window. Handles UI events that need
// direct window interaction (like showing modal dialogs), which
// don't fit cleanly into the ViewModel layer.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvUtil;
using PurplePen;
using PurplePen.ViewModels;
using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AvPurplePen.Views
{
    /// <summary>
    /// The main application window.
    /// </summary>
    public partial class MainWindow : Window
    {
        private MousePointerShape _mousePointerShape = new MousePointerShape(PredefinedMousePointerShape.Arrow);
        private int topologyFitRevision = -1;

        // Has the MousePointerShape that should be used in the map viewer.
        public static readonly DirectProperty<MainWindow, MousePointerShape> MapMousePointerShapeProperty =
                AvaloniaProperty.RegisterDirect<MainWindow, MousePointerShape>(
                    nameof(MapMousePointerShape),
                    getter: o => o.MapMousePointerShape,
                    setter: (o, value) => o.MapMousePointerShape = value);

        /// <summary>
        /// Initializes the main window and its components.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();
            ApplicationIdleService.ApplicationIdle += ApplicationIdle;
        }

        public MousePointerShape MapMousePointerShape {
            get => _mousePointerShape;
            set {
                _mousePointerShape = value;
                mapViewer.Cursor = Cursors.CursorFromMousePointerShape(value);
                mapViewerTopology.Cursor = Cursors.CursorFromMousePointerShape(value);
            }
        }

        // Mouse activity in the main map viewer.
        private async void MapViewer_MouseActivity(object? sender, MapViewer.FancyMouseEventArgs e)
        {
            await HandleMapViewerMouseActivity(mapViewer, false, e);
        }

        // Mouse activity in the control-ordering topology viewer.
        private async void TopologyViewer_MouseActivity(object? sender, MapViewer.FancyMouseEventArgs e)
        {
            await HandleMapViewerMouseActivity(mapViewerTopology, true, e);
        }

        // Routes a map viewer mouse gesture to the matching controller pane.
        private async Task HandleMapViewerMouseActivity(MapViewer activeMapViewer, bool topologyPane, MapViewer.FancyMouseEventArgs e)
        {
            MainWindowViewModel? vm = this.DataContext as MainWindowViewModel;
            if (vm == null)
                return;

            // Only left and right buttons have meaning (except for move)
            if (e.Button != MouseButton.Left && e.Button != MouseButton.Right && e.FancyAction != MapViewer.FancyMouseAction.Move)
                return;

            bool isRightButton = (e.Button == MouseButton.Right);
            PointF location = Conv.ToPointF(e.WorldLocation);
            PointF locationStart = Conv.ToPointF(e.WorldDragStart);
            float pixelSize = activeMapViewer.PixelSize;
            DragAction dragAction = DragAction.None;
            
            switch (e.FancyAction) {
            case MapViewer.FancyMouseAction.Move:
#if PORTING
                // Do we need to deal with leave here to report outside the viewport?
#endif
                if (topologyPane)
                    vm.TopologyViewerMouseMove(location, pixelSize);
                else
                    vm.MapViewerMouseMove(location, pixelSize);
                break;

            case MapViewer.FancyMouseAction.Down:
                if (isRightButton) {
                    dragAction = topologyPane
                        ? vm.TopologyViewerRightButtonDown(location, pixelSize)
                        : vm.MapViewerRightButtonDown(location, pixelSize);
                }
                else {
                    dragAction = topologyPane
                        ? vm.TopologyViewerLeftButtonDown(location, pixelSize)
                        : vm.MapViewerLeftButtonDown(location, pixelSize);
                }
                break;

            case MapViewer.FancyMouseAction.Drag:
                if (isRightButton) {
                    if (topologyPane)
                        vm.TopologyViewerRightButtonDrag(location, locationStart, pixelSize);
                    else
                        vm.MapViewerRightButtonDrag(location, locationStart, pixelSize);
                }
                else {
                    if (topologyPane)
                        vm.TopologyViewerLeftButtonDrag(location, locationStart, pixelSize);
                    else
                        vm.MapViewerLeftButtonDrag(location, locationStart, pixelSize);
                }
                break;

            case MapViewer.FancyMouseAction.Up:
                if (isRightButton) {
                    if (topologyPane)
                        vm.TopologyViewerRightButtonUp(location, pixelSize);
                    else
                        vm.MapViewerRightButtonUp(location, pixelSize);
                }
                else {
                    if (topologyPane)
                        vm.TopologyViewerLeftButtonUp(location, pixelSize);
                    else
                        vm.MapViewerLeftButtonUp(location, pixelSize);
                }
                break;

            case MapViewer.FancyMouseAction.DragEnd:
                if (isRightButton) {
                    if (topologyPane)
                        await vm.TopologyViewerRightButtonEndDrag(location, locationStart, pixelSize);
                    else
                        await vm.MapViewerRightButtonEndDrag(location, locationStart, pixelSize);
                }
                else {
                    if (topologyPane)
                        await vm.TopologyViewerLeftButtonEndDrag(location, locationStart, pixelSize);
                    else
                        await vm.MapViewerLeftButtonEndDrag(location, locationStart, pixelSize);
                }
                break;

            case MapViewer.FancyMouseAction.Click:
                if (isRightButton) {
                    if (topologyPane)
                        await vm.TopologyViewerRightButtonClick(location, pixelSize);
                    else
                        await vm.MapViewerRightButtonClick(location, pixelSize);
                }
                else {
                    if (topologyPane)
                        await vm.TopologyViewerLeftButtonClick(location, pixelSize);
                    else
                        await vm.MapViewerLeftButtonClick(location, pixelSize);
                }
                break;

            case MapViewer.FancyMouseAction.DragCancel:
                if (isRightButton) {
                    if (topologyPane)
                        vm.TopologyViewerRightButtonCancelDrag();
                    else
                        vm.MapViewerRightButtonCancelDrag();
                }
                else {
                    if (topologyPane)
                        vm.TopologyViewerLeftButtonCancelDrag();
                    else
                        vm.MapViewerLeftButtonCancelDrag();
                }
                break;

            case MapViewer.FancyMouseAction.Hover:
#if !PORTING
                // handle hover
#endif
                break;

            default:
                break;
            }

            switch (dragAction) {
            case DragAction.None:
                e.MouseDownResult = MapViewer.MouseDownResult.None; break;
            case DragAction.SuppressClick:
                e.MouseDownResult = MapViewer.MouseDownResult.SuppressClick; break;
            case DragAction.MapDrag:
                e.MouseDownResult = MapViewer.MouseDownResult.ImmediatePan;  break;
            case DragAction.ImmediateDrag:
                e.MouseDownResult = MapViewer.MouseDownResult.ImmediateDrag; break;
            case DragAction.DelayedDrag:
                e.MouseDownResult = MapViewer.MouseDownResult.DelayedDrag; break;
            default:
                break;
            }
        }


        // This is called when the application becomes idle after processing input. We can use this to update
        // the UI in response to changes that may have occurred.
        private void ApplicationIdle(object? sender, System.EventArgs e)
        {
            if (this.IsVisible) {
                // The application is idle. If the application state has changed, update the
                // user interface to match.
                if (this.DataContext is MainWindowViewModel viewModel) {
                    viewModel.UpdateStateOnIdle();
                    FitTopologyIfNeeded(viewModel, false);
                }
            }
        }

        // Fits the topology viewer after its layout or visibility changes.
        private void MapViewerTopology_SizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (this.DataContext is MainWindowViewModel viewModel) {
                FitTopologyIfNeeded(viewModel, true);
            }
        }

        // Fits the ordering view to its content, capped at the legacy 100% zoom.
        private void FitTopologyIfNeeded(MainWindowViewModel viewModel, bool force)
        {
            if (!viewModel.IsTopologyVisible)
                return;
            if (!force && topologyFitRevision == viewModel.TopologyFitRevision)
                return;

            mapViewerTopology.ShowAll(1.0F);
            topologyFitRevision = viewModel.TopologyFitRevision;
        }
    }
}
