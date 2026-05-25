// MobileMainView.axaml.cs
//
// Root view for the iOS proof-of-concept.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvUtil;
using PurplePen;
using PurplePen.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;

namespace AvPurplePen.Views
{
    /// <summary>
    /// Single-view mobile shell that imports a Purple Pen file and its map via
    /// storage-provider bookmarks, then feeds local copies to the existing controller.
    /// </summary>
    public partial class MobileMainView : UserControl
    {
        private readonly MobileDocumentStore documentStore = new MobileDocumentStore();
        private readonly DeviceHeadingService headingService = new DeviceHeadingService();
        private static readonly Avalonia.Media.FontFamily DescriptionSheetFontFamily = new Avalonia.Media.FontFamily("avares://AvPurplePen/Assets/DescriptionFonts#Roboto Condensed");
        private readonly MainWindowViewModel viewModel;
        private readonly Controller controller;
        private bool hasLoadedDocument;
        private bool restoredInitialPair;
        private bool fitMapWhenReady;
        private bool draggingSheet;
        private double sheetDragStartY;
        private double sheetDragStartHeight;
        private double requestedSheetHeight = LoadedSheetHeight;
        private Flyout? courseFlyout;
        private Flyout? filesFlyout;
        private IInsetsManager? insetsManager;
        private Thickness safeAreaPadding = new Thickness();
        private HeadingMode headingMode = HeadingMode.MagneticNorthUp;

        private const double LoadedSheetHeight = 245;
        private const double EmptySheetHeight = 330;
        private const double LoadedMinimumSheetHeight = 24;
        private const double EmptyMinimumSheetHeight = 290;
        private const double SheetTopClearance = 70;
        private const float SelectedControlViewSize = 28.0F;
        private const float SelectedControlViewPadding = 6.0F;
        private const float SelectedControlMaxZoom = 5.0F;
        private const double FloatingControlMargin = 12.0;
        private const double HeadingButtonSize = 50.0;
        private const double CoursePickerWidth = 250.0;

        private enum HeadingMode
        {
            MagneticNorthUp,
            SelectedControlToNextUp,
            CurrentBearingUp
        }

        /// <summary>
        /// Creates the mobile root view and its controller.
        /// </summary>
        public MobileMainView()
        {
            InitializeComponent();

            viewModel = new MainWindowViewModel();
            controller = new Controller(viewModel);
            DataContext = viewModel;

            Loaded += MobileMainView_Loaded;
            viewModel.PropertyChanged += ViewModel_PropertyChanged;
            viewModel.TabNames.CollectionChanged += TabNames_CollectionChanged;
            viewModel.DescriptionViewerViewModel.PropertyChanged += DescriptionViewerViewModel_PropertyChanged;
            headingService.HeadingChanged += HeadingService_HeadingChanged;

            SetSheetHeight(EmptySheetHeight);
            UpdateStatus(null, "Choose a Purple Pen file and its map.");
        }

        /// <summary>
        /// Stores the active top level for services that need platform APIs.
        /// </summary>
        /// <param name="e">Visual tree attachment details.</param>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            MobileTopLevelProvider.TopLevel = topLevel;
            AttachInsetsManager(topLevel);
        }

        /// <summary>
        /// Clears the active top level when this root view is detached.
        /// </summary>
        /// <param name="e">Visual tree attachment details.</param>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            DetachInsetsManager();
            headingService.Stop();

            if (ReferenceEquals(MobileTopLevelProvider.TopLevel, TopLevel.GetTopLevel(this))) {
                MobileTopLevelProvider.TopLevel = null;
            }

            base.OnDetachedFromVisualTree(e);
        }

        /// <summary>
        /// Restores the last imported pair after the top level is available.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void MobileMainView_Loaded(object? sender, RoutedEventArgs e)
        {
            if (restoredInitialPair) {
                return;
            }

            restoredInitialPair = true;
            await RestoreInitialPairAsync();
        }

        /// <summary>
        /// Opens the storage picker for a Purple Pen event file.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void ChooseEventButton_Click(object? sender, RoutedEventArgs e)
        {
            await ChooseEventAsync();
        }

        /// <summary>
        /// Imports a Purple Pen event file selected by the user.
        /// </summary>
        private async Task ChooseEventAsync()
        {
            IStorageFile? file = await PickSingleFileAsync(
                "Choose Purple Pen File",
                new FilePickerFileType("Purple Pen files") { Patterns = new[] { "*.ppen" } });

            if (file == null) {
                return;
            }

            MobileDocumentPair pair = await documentStore.ImportEventAsync(file);
            UpdateStatus(pair, "Purple Pen file imported.");
        }

        /// <summary>
        /// Opens the storage picker for a map file.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void ChooseMapButton_Click(object? sender, RoutedEventArgs e)
        {
            await ChooseMapAsync();
        }

        /// <summary>
        /// Imports a map file selected by the user.
        /// </summary>
        private async Task ChooseMapAsync()
        {
            IStorageFile? file = await PickSingleFileAsync(
                "Choose Map File",
                new FilePickerFileType("Map files") {
                    Patterns = new[] { "*.ocd", "*.omap", "*.xmap", "*.pdf", "*.jpg", "*.jpeg", "*.png", "*.tif", "*.tiff", "*.bmp", "*.gif" }
                });

            if (file == null) {
                return;
            }

            MobileDocumentPair pair = await documentStore.ImportMapAsync(file);
            UpdateStatus(pair, "Map file imported.");
        }

        /// <summary>
        /// Loads the currently imported document pair.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void LoadButton_Click(object? sender, RoutedEventArgs e)
        {
            await LoadCurrentPairAsync();
        }

        /// <summary>
        /// Fits the map to the current viewport.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private void FitButton_Click(object? sender, RoutedEventArgs e)
        {
            FitMapToContent();
        }

        /// <summary>
        /// Advances the mobile map heading mode.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private void HeadingButton_Click(object? sender, RoutedEventArgs e)
        {
            headingMode = NextHeadingMode(headingMode);
            ApplyHeadingMode();
        }

        /// <summary>
        /// Opens course selection from the course name box in the description sheet.
        /// </summary>
        /// <param name="sender">The description viewer.</param>
        /// <param name="e">The event arguments.</param>
        private void DescriptionViewer_CourseNameTapped(object? sender, EventArgs e)
        {
            ShowCoursePicker(descriptionViewer);
        }

        /// <summary>
        /// Focuses the map after the user taps a course-object row in the description sheet.
        /// </summary>
        /// <param name="sender">The description viewer.</param>
        /// <param name="e">The event arguments.</param>
        private void DescriptionViewer_CourseObjectLineTapped(object? sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(UpdateAfterDescriptionSelection);
        }

        /// <summary>
        /// Opens the document action flyout.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private void FilesButton_Click(object? sender, RoutedEventArgs e)
        {
            ShowFilesFlyout(sender as Control ?? filesButton);
        }

        /// <summary>
        /// Keeps the map fitted after the mobile layout gets its first real size.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The size change details.</param>
        private void MapViewer_SizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (fitMapWhenReady) {
                FitMapToContent();
            }
        }

        /// <summary>
        /// Keeps the bottom sheet within the current screen size.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The size change details.</param>
        private void MobileRoot_SizeChanged(object? sender, SizeChangedEventArgs e)
        {
            SetSheetHeight(requestedSheetHeight, false);
        }

        /// <summary>
        /// Starts listening to safe-area inset changes for this top level.
        /// </summary>
        /// <param name="topLevel">The attached top level.</param>
        private void AttachInsetsManager(TopLevel? topLevel)
        {
            DetachInsetsManager();

            insetsManager = topLevel?.InsetsManager;
            if (insetsManager != null) {
                safeAreaPadding = insetsManager.SafeAreaPadding;
                insetsManager.SafeAreaChanged += InsetsManager_SafeAreaChanged;
            }
            else {
                safeAreaPadding = new Thickness();
            }

            ApplySafeAreaInsets();
        }

        /// <summary>
        /// Stops listening to safe-area inset changes.
        /// </summary>
        private void DetachInsetsManager()
        {
            if (insetsManager != null) {
                insetsManager.SafeAreaChanged -= InsetsManager_SafeAreaChanged;
                insetsManager = null;
            }
        }

        /// <summary>
        /// Updates mobile overlays when the platform safe area changes.
        /// </summary>
        /// <param name="sender">The inset manager.</param>
        /// <param name="e">The safe-area change details.</param>
        private void InsetsManager_SafeAreaChanged(object? sender, SafeAreaChangedArgs e)
        {
            safeAreaPadding = e.SafeAreaPadding;
            ApplySafeAreaInsets();
        }

        /// <summary>
        /// Keeps controls out of unsafe regions while drawing the map and sheet edge-to-edge.
        /// </summary>
        private void ApplySafeAreaInsets()
        {
            topBar.Margin = new Thickness(10, safeAreaPadding.Top + 10, 10, 0);
            SetSheetHeight(requestedSheetHeight, false);
        }

        /// <summary>
        /// Routes read-only map gestures: drag pans the map and tap selects a course object.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The map mouse event.</param>
        private async void MapViewer_MouseActivity(object? sender, MapViewer.FancyMouseEventArgs e)
        {
            PointF location = Conv.ToPointF(e.WorldLocation);
            float pixelSize = mapViewer.PixelSize;

            switch (e.FancyAction) {
            case MapViewer.FancyMouseAction.Move:
                viewModel.MapViewerMouseMove(location, pixelSize);
                break;

            case MapViewer.FancyMouseAction.Down:
                if (e.Button == MouseButton.Left) {
                    e.MouseDownResult = MapViewer.MouseDownResult.DelayedPan;
                }
                break;

            case MapViewer.FancyMouseAction.Click:
                if (hasLoadedDocument && e.Button == MouseButton.Left) {
                    await viewModel.MapViewerLeftButtonClick(location, pixelSize);
                    UpdateAfterControllerInteraction();
                    ApplyHeadingModeAfterSelectionChanged();
                    RevealSheetForSelection();
                }
                break;
            }
        }

        /// <summary>
        /// Starts dragging the bottom sheet.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The pointer press details.</param>
        private void SheetDragSurface_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            PointerPoint point = e.GetCurrentPoint(mobileRoot);
            if (!point.Properties.IsLeftButtonPressed) {
                return;
            }

            draggingSheet = true;
            sheetDragStartY = point.Position.Y;
            sheetDragStartHeight = requestedSheetHeight;
            e.Pointer.Capture(sheetDragSurface);
            e.Handled = true;
        }

        /// <summary>
        /// Resizes the bottom sheet while the drag handle is moving.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The pointer move details.</param>
        private void SheetDragSurface_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (!draggingSheet) {
                return;
            }

            Avalonia.Point position = e.GetCurrentPoint(mobileRoot).Position;
            double deltaY = position.Y - sheetDragStartY;
            SetSheetHeight(sheetDragStartHeight - deltaY);
            e.Handled = true;
        }

        /// <summary>
        /// Finishes dragging the bottom sheet.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The pointer release details.</param>
        private void SheetDragSurface_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            draggingSheet = false;
            e.Pointer.Capture(null);
            FocusMapOnSelection();
            e.Handled = true;
        }

        /// <summary>
        /// Cancels sheet dragging when pointer capture is lost.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The pointer capture details.</param>
        private void SheetDragSurface_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            draggingSheet = false;
        }

        /// <summary>
        /// Restores bookmark-backed local copies from the prior run and loads them if possible.
        /// </summary>
        private async Task RestoreInitialPairAsync()
        {
            MobileDocumentPair? pair = await documentStore.LoadAsync();
            if (pair == null) {
                UpdateStatus(null, "Choose a Purple Pen file and its map.");
                return;
            }

            IStorageProvider? storageProvider = GetStorageProvider();
            if (storageProvider != null) {
                pair = await documentStore.RefreshLocalCopiesFromBookmarksAsync(storageProvider, pair);
            }

            UpdateStatus(pair, "Restored previous file choices.");

            if (File.Exists(pair.EventLocalPath)) {
                await LoadCurrentPairAsync();
            }
        }

        /// <summary>
        /// Loads the current pair from the local sandbox copies.
        /// </summary>
        private async Task LoadCurrentPairAsync()
        {
            MobileDocumentPair? pair = await documentStore.LoadAsync();
            if (pair == null || string.IsNullOrEmpty(pair.EventLocalPath)) {
                UpdateStatus(pair, "Choose a Purple Pen file first.");
                return;
            }

            if (!File.Exists(pair.EventLocalPath)) {
                UpdateStatus(pair, "The local Purple Pen copy is missing.");
                return;
            }

            try {
                UpdateStatus(pair, "Loading...");

                bool success;
                if (hasLoadedDocument) {
                    success = await controller.LoadNewFile(pair.EventLocalPath);
                }
                else {
                    success = await controller.LoadInitialFile(pair.EventLocalPath, true);
                }

                if (!success) {
                    UpdateStatus(pair, "The Purple Pen file could not be loaded.");
                    return;
                }

                hasLoadedDocument = true;
                ApplySelectedMapIfNeeded(pair);
                UpdateAfterControllerInteraction();
                ApplyHeadingMode();
                fitMapWhenReady = true;
                Dispatcher.UIThread.Post(FitMapToContent);
                SetSheetHeight(LoadedSheetHeight);
                UpdateStatus(pair, "Loaded.");
            }
            catch (Exception ex) {
                UpdateStatus(pair, "Load failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Uses the explicitly selected map if the event could not find its map
        /// by file name in the local import directory.
        /// </summary>
        /// <param name="pair">The currently imported document pair.</param>
        private void ApplySelectedMapIfNeeded(MobileDocumentPair pair)
        {
            if (string.IsNullOrEmpty(pair.MapLocalPath) || !File.Exists(pair.MapLocalPath)) {
                return;
            }

            string selectedMapPath = Path.GetFullPath(pair.MapLocalPath);
            string? currentMapPath = controller.MapFileName;
            if (!string.IsNullOrEmpty(currentMapPath) &&
                string.Equals(Path.GetFullPath(currentMapPath), selectedMapPath, StringComparison.OrdinalIgnoreCase)) {
                return;
            }

            MapType mapType = controller.MapType;
            float scale = controller.MapScale;
            float dpi = 0;

            if (mapType == MapType.None) {
                mapType = InferMapType(selectedMapPath);
            }

            if (mapType == MapType.None) {
                return;
            }

            if (scale <= 0) {
                scale = 15000;
            }

            if (mapType == MapType.Bitmap) {
                try {
                    dpi = controller.MapDpi;
                }
                catch (InvalidOperationException) {
                    dpi = 96;
                }
            }

            controller.ChangeMapFile(mapType, selectedMapPath, scale, dpi);
        }

        /// <summary>
        /// Opens a single-file picker with the given primary file type.
        /// </summary>
        /// <param name="title">The picker title.</param>
        /// <param name="fileType">The primary file type filter.</param>
        /// <returns>The selected storage file, or null.</returns>
        private async Task<IStorageFile?> PickSingleFileAsync(string title, FilePickerFileType fileType)
        {
            IStorageProvider? storageProvider = GetStorageProvider();
            if (storageProvider == null) {
                UpdateStatus(await documentStore.LoadAsync(), "Storage provider is not ready yet.");
                return null;
            }

            FilePickerOpenOptions options = new FilePickerOpenOptions {
                AllowMultiple = false,
                Title = title,
                FileTypeFilter = new[] {
                    fileType,
                    new FilePickerFileType("All files") { Patterns = new[] { "*" } }
                }
            };

            IReadOnlyList<IStorageFile> files = await storageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0) {
                return null;
            }

            return files[0];
        }

        /// <summary>
        /// Gets the active storage provider.
        /// </summary>
        /// <returns>The storage provider, or null before the top level is attached.</returns>
        private IStorageProvider? GetStorageProvider()
        {
            return MobileTopLevelProvider.TopLevel?.StorageProvider;
        }

        /// <summary>
        /// Fits the map to the available viewer size when enough layout exists.
        /// </summary>
        private void FitMapToContent()
        {
            if (viewModel.MapDisplay == null || mapViewer.Bounds.Width <= 0 || mapViewer.Bounds.Height <= 0) {
                fitMapWhenReady = true;
                return;
            }

            mapViewer.ShowAll();
            fitMapWhenReady = false;
        }

        /// <summary>
        /// Refreshes view-model derived state after controller input changes.
        /// </summary>
        private void UpdateAfterControllerInteraction()
        {
            viewModel.UpdateStateOnIdle();
            RefreshMobileState();
        }

        /// <summary>
        /// Ensures the sheet is tall enough to show the selected control row.
        /// </summary>
        private void RevealSheetForSelection()
        {
            SelectedLines? selection = viewModel.DescriptionViewerViewModel.Selection;
            if (selection == null || selection.FirstLine < 0) {
                return;
            }

            double usefulHeight = Math.Min(MaximumSheetHeight(), LoadedSheetHeight);
            if (bottomSheet.Height < usefulHeight) {
                SetSheetHeight(usefulHeight);
            }
        }

        /// <summary>
        /// Gets the next heading mode in the mobile heading cycle.
        /// </summary>
        /// <param name="currentMode">The current heading mode.</param>
        /// <returns>The next heading mode.</returns>
        private static HeadingMode NextHeadingMode(HeadingMode currentMode)
        {
            switch (currentMode) {
            case HeadingMode.MagneticNorthUp:
                return HeadingMode.SelectedControlToNextUp;

            case HeadingMode.SelectedControlToNextUp:
                return HeadingMode.CurrentBearingUp;

            default:
                return HeadingMode.MagneticNorthUp;
            }
        }

        /// <summary>
        /// Applies the current mobile heading mode to the map viewer.
        /// </summary>
        private void ApplyHeadingMode()
        {
            switch (headingMode) {
            case HeadingMode.MagneticNorthUp:
                headingService.Stop();
                mapViewer.BearingUpDegrees = 0.0F;
                break;

            case HeadingMode.SelectedControlToNextUp:
                headingService.Stop();
                ApplySelectedControlBearing();
                break;

            case HeadingMode.CurrentBearingUp:
                headingService.Start();
                ApplyCurrentDeviceHeading();
                break;
            }

            UpdateHeadingButton();
        }

        /// <summary>
        /// Reapplies heading modes that depend on the current selection.
        /// </summary>
        private void ApplyHeadingModeAfterSelectionChanged()
        {
            if (headingMode == HeadingMode.SelectedControlToNextUp) {
                ApplyHeadingMode();
            }
        }

        /// <summary>
        /// Applies the selected-control-to-next-control bearing, if available.
        /// </summary>
        private void ApplySelectedControlBearing()
        {
            float bearingDegrees;
            if (controller.TryGetSelectedControlToNextBearing(out bearingDegrees)) {
                mapViewer.BearingUpDegrees = bearingDegrees;
            }
        }

        /// <summary>
        /// Applies the current device magnetic heading, if available.
        /// </summary>
        private void ApplyCurrentDeviceHeading()
        {
            double? headingDegrees = headingService.MagneticHeadingDegrees;
            if (headingDegrees.HasValue) {
                mapViewer.BearingUpDegrees = (float)headingDegrees.Value;
            }
        }

        /// <summary>
        /// Updates the heading button label and tooltip for the current mode.
        /// </summary>
        private void UpdateHeadingButton()
        {
            switch (headingMode) {
            case HeadingMode.MagneticNorthUp:
                headingButtonText.Text = "N";
                ToolTip.SetTip(headingButton, "Magnetic north up");
                break;

            case HeadingMode.SelectedControlToNextUp:
                headingButtonText.Text = "Leg";
                ToolTip.SetTip(headingButton, "Selected control to next up");
                break;

            case HeadingMode.CurrentBearingUp:
                headingButtonText.Text = "Hdg";
                ToolTip.SetTip(headingButton, headingService.IsAvailable ? "Current bearing up" : "Heading unavailable");
                break;
            }
        }

        /// <summary>
        /// Keeps the heading button floating just above the sheet.
        /// </summary>
        private void UpdateHeadingButtonPosition()
        {
            double visibleMapHeight = VisibleMapHeight();
            headingButton.IsVisible = hasLoadedDocument && visibleMapHeight >= 96.0;

            double sheetHeight = bottomSheet.Height;
            if (!double.IsFinite(sheetHeight) || sheetHeight < 0.0) {
                sheetHeight = 0.0;
            }

            double desiredBottomMargin = sheetHeight + FloatingControlMargin;
            double safeAreaTop = safeAreaPadding.Top;
            if (!double.IsFinite(safeAreaTop) || safeAreaTop < 0.0) {
                safeAreaTop = 0.0;
            }

            double buttonHeight = headingButton.Bounds.Height;
            if (!double.IsFinite(buttonHeight) || buttonHeight <= 0.0) {
                buttonHeight = HeadingButtonSize;
            }

            double maximumBottomMargin = desiredBottomMargin;
            double rootHeight = mobileRoot.Bounds.Height;
            if (double.IsFinite(rootHeight) && rootHeight > 0.0) {
                double topLimit = safeAreaTop + 68.0;
                maximumBottomMargin = Math.Max(FloatingControlMargin, rootHeight - topLimit - buttonHeight);
            }

            double bottomMargin = Math.Min(desiredBottomMargin, maximumBottomMargin);
            headingButton.Margin = new Thickness(0, 0, 12, bottomMargin);
        }

        /// <summary>
        /// Gets the logical-pixel map viewport that is not covered by the bottom sheet.
        /// </summary>
        /// <returns>The uncovered map viewport.</returns>
        private Rect VisibleMapViewport()
        {
            return new Rect(0, 0, Math.Max(1.0, mapViewer.Bounds.Width), Math.Max(1.0, VisibleMapHeight()));
        }

        /// <summary>
        /// Gets the logical-pixel height of the map area above the bottom sheet.
        /// </summary>
        /// <returns>The uncovered map height.</returns>
        private double VisibleMapHeight()
        {
            double rootHeight = mobileRoot.Bounds.Height;
            if (rootHeight <= 0) {
                return mapViewer.Bounds.Height;
            }

            return Math.Max(0.0, rootHeight - bottomSheet.Height);
        }

        /// <summary>
        /// Centers the map on the current selected course object at a close mobile zoom.
        /// </summary>
        private void FocusMapOnSelection()
        {
            if (!hasLoadedDocument || mapViewer.Bounds.Width <= 0 || mapViewer.Bounds.Height <= 0) {
                return;
            }

            RectangleF selectionBounds;
            if (!TryGetSelectionBounds(out selectionBounds)) {
                return;
            }

            selectionBounds.Inflate(SelectedControlViewPadding, SelectedControlViewPadding);
            selectionBounds = ExpandToMinimumSize(selectionBounds, SelectedControlViewSize);
            mapViewer.ShowRectangle(selectionBounds, VisibleMapViewport(), SelectedControlMaxZoom);
        }

        /// <summary>
        /// Gets the combined bounds of the current map highlights.
        /// </summary>
        /// <param name="bounds">Receives the combined world-coordinate bounds.</param>
        /// <returns>True if at least one highlight had usable bounds.</returns>
        private bool TryGetSelectionBounds(out RectangleF bounds)
        {
            bounds = RectangleF.Empty;

            IMapViewerHighlight[]? highlights = viewModel.MapHighlights;
            if (highlights == null || highlights.Length == 0) {
                return false;
            }

            bool hasBounds = false;
            foreach (IMapViewerHighlight highlight in highlights) {
                if (highlight == null) {
                    continue;
                }

                RectangleF highlightBounds = highlight.GetHighlightBounds();
                if (float.IsNaN(highlightBounds.Left) || float.IsNaN(highlightBounds.Top) ||
                    float.IsNaN(highlightBounds.Right) || float.IsNaN(highlightBounds.Bottom)) {
                    continue;
                }

                if (!hasBounds) {
                    bounds = highlightBounds;
                    hasBounds = true;
                }
                else {
                    bounds = RectangleF.Union(bounds, highlightBounds);
                }
            }

            return hasBounds;
        }

        /// <summary>
        /// Expands a world-coordinate rectangle to at least the requested width and height.
        /// </summary>
        /// <param name="rectangle">The rectangle to expand.</param>
        /// <param name="minimumSize">The minimum width and height in map units.</param>
        /// <returns>The expanded rectangle.</returns>
        private static RectangleF ExpandToMinimumSize(RectangleF rectangle, float minimumSize)
        {
            float centerX = rectangle.Left + rectangle.Width / 2.0F;
            float centerY = rectangle.Top + rectangle.Height / 2.0F;
            float width = Math.Max(rectangle.Width, minimumSize);
            float height = Math.Max(rectangle.Height, minimumSize);

            return new RectangleF(centerX - width / 2.0F, centerY - height / 2.0F, width, height);
        }

        /// <summary>
        /// Updates mobile-only labels and visibility from the current app state.
        /// </summary>
        private void RefreshMobileState()
        {
            descriptionViewer.IsVisible = hasLoadedDocument;
            emptyPanel.IsVisible = !hasLoadedDocument;
            headingButton.IsVisible = hasLoadedDocument;
            SetSheetHeight(requestedSheetHeight, false);
            UpdateHeadingButton();
        }

        /// <summary>
        /// Shows a flyout with all course tabs.
        /// </summary>
        /// <param name="anchor">The control to anchor the flyout to.</param>
        private void ShowCoursePicker(Control anchor)
        {
            if (!hasLoadedDocument || viewModel.TabNames.Count == 0) {
                return;
            }

            courseFlyout?.Hide();

            Grid table = new Grid {
                Width = CoursePickerWidth,
                ColumnDefinitions = new ColumnDefinitions("*")
            };

            for (int i = 0; i < viewModel.TabNames.Count; i++) {
                int courseIndex = i;
                Button button = CreateCoursePickerRow(viewModel.TabNames[i], courseIndex == viewModel.SelectedTabIndex, i == viewModel.TabNames.Count - 1);
                int row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetRow(button, row);

                button.Click += (buttonSender, buttonArgs) => {
                    viewModel.SelectedTabIndex = courseIndex;
                    courseFlyout?.Hide();
                    UpdateAfterControllerInteraction();
                    ApplyHeadingModeAfterSelectionChanged();
                    RevealSheetForSelection();
                };

                table.Children.Add(button);
            }

            Border courseSheet = new Border {
                Width = CoursePickerWidth,
                Background = Avalonia.Media.Brushes.White,
                BorderBrush = Avalonia.Media.Brushes.Black,
                BorderThickness = new Thickness(1),
                Child = table
            };

            courseFlyout = new Flyout {
                Content = courseSheet
            };
            courseFlyout.ShowAt(anchor);
        }

        /// <summary>
        /// Creates a course-picker row.
        /// </summary>
        /// <param name="courseName">The displayed course name.</param>
        /// <param name="selected">Whether this is the current course.</param>
        /// <param name="lastRow">Whether this is the last table row.</param>
        /// <returns>A button row for the course picker.</returns>
        private static Button CreateCoursePickerRow(string courseName, bool selected, bool lastRow)
        {
            Button button = new Button {
                Height = 35,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Background = Avalonia.Media.Brushes.Transparent,
                BorderBrush = Avalonia.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
                FontFamily = DescriptionSheetFontFamily,
                Content = CreateCoursePickerCell(courseName, selected, lastRow)
            };
            button.Classes.Add("coursePickerRow");
            if (selected) {
                button.Classes.Add("selected");
            }

            return button;
        }

        /// <summary>
        /// Creates one cell in the course-picker table.
        /// </summary>
        /// <param name="text">The text to show.</param>
        /// <param name="selected">Whether this row is selected.</param>
        /// <param name="lastRow">Whether this is the last table row.</param>
        /// <returns>The configured table cell.</returns>
        private static Border CreateCoursePickerCell(string text, bool selected, bool lastRow)
        {
            TextBlock textBlock = CreateCoursePickerText(text, selected);
            textBlock.Margin = new Thickness(10, 0, 10, 0);

            Border cell = new Border {
                Background = Avalonia.Media.Brushes.Transparent,
                BorderBrush = Avalonia.Media.Brushes.Black,
                BorderThickness = new Thickness(0, 0, 0, lastRow ? 0 : 1),
                Child = textBlock
            };
            return cell;
        }

        /// <summary>
        /// Creates text for the course-picker sheet.
        /// </summary>
        /// <param name="text">The text to show.</param>
        /// <param name="bold">Whether to use bold weight.</param>
        /// <returns>The configured text block.</returns>
        private static TextBlock CreateCoursePickerText(string text, bool bold)
        {
            TextBlock textBlock = new TextBlock {
                Text = text,
                FontFamily = DescriptionSheetFontFamily,
                FontSize = 18,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                Foreground = Avalonia.Media.Brushes.Black,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
            };
            textBlock.Classes.Add("coursePickerText");
            return textBlock;
        }

        /// <summary>
        /// Shows the file import and load actions.
        /// </summary>
        /// <param name="anchor">The control to anchor the flyout to.</param>
        private void ShowFilesFlyout(Control anchor)
        {
            filesFlyout?.Hide();

            StackPanel panel = new StackPanel {
                Width = 250,
                Spacing = 8,
                Margin = new Thickness(4)
            };

            Button eventButton = CreateFlyoutButton("Choose Purple Pen file");
            eventButton.Click += FilesChooseEventButton_Click;

            Button mapButton = CreateFlyoutButton("Choose map file");
            mapButton.Click += FilesChooseMapButton_Click;

            Button loadPairButton = CreateFlyoutButton("Load current pair");
            loadPairButton.IsEnabled = loadButton.IsEnabled;
            loadPairButton.Click += FilesLoadButton_Click;

            panel.Children.Add(eventButton);
            panel.Children.Add(mapButton);
            panel.Children.Add(loadPairButton);

            filesFlyout = new Flyout {
                Content = panel
            };
            filesFlyout.ShowAt(anchor);
        }

        /// <summary>
        /// Handles the file flyout's event-import action.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void FilesChooseEventButton_Click(object? sender, RoutedEventArgs e)
        {
            filesFlyout?.Hide();
            await ChooseEventAsync();
        }

        /// <summary>
        /// Handles the file flyout's map-import action.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void FilesChooseMapButton_Click(object? sender, RoutedEventArgs e)
        {
            filesFlyout?.Hide();
            await ChooseMapAsync();
        }

        /// <summary>
        /// Handles the file flyout's load action.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The event arguments.</param>
        private async void FilesLoadButton_Click(object? sender, RoutedEventArgs e)
        {
            filesFlyout?.Hide();
            await LoadCurrentPairAsync();
        }

        /// <summary>
        /// Creates a compact flyout button.
        /// </summary>
        /// <param name="text">The button text.</param>
        /// <returns>A button configured for flyout content.</returns>
        private static Button CreateFlyoutButton(string text)
        {
            Button button = new Button {
                MinHeight = 42,
                Padding = new Thickness(12, 8),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Content = new TextBlock {
                    Text = text,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            return button;
        }

        /// <summary>
        /// Sets and stores the bottom-sheet height.
        /// </summary>
        /// <param name="height">The requested sheet height.</param>
        /// <param name="remember">Whether to remember this as the desired height.</param>
        private void SetSheetHeight(double height, bool remember = true)
        {
            double clampedHeight = ClampSheetHeight(height);
            bottomSheet.Height = clampedHeight + BottomSurfaceExtension();
            UpdateHeadingButtonPosition();

            if (remember) {
                requestedSheetHeight = clampedHeight;
            }
        }

        /// <summary>
        /// Keeps a sheet height within the usable mobile viewport.
        /// </summary>
        /// <param name="height">The requested sheet height.</param>
        /// <returns>The clamped height.</returns>
        private double ClampSheetHeight(double height)
        {
            double minimumHeight = hasLoadedDocument ? LoadedMinimumSheetHeight : EmptyMinimumSheetHeight;
            double rootHeight = mobileRoot.Bounds.Height;
            if (rootHeight <= 0) {
                return Math.Max(minimumHeight, height);
            }

            double maximumHeight = MaximumSheetHeight();
            return Math.Max(minimumHeight, Math.Min(maximumHeight, height));
        }

        /// <summary>
        /// Calculates the tallest sheet height that leaves the map controls visible.
        /// </summary>
        /// <returns>The maximum sheet height.</returns>
        private double MaximumSheetHeight()
        {
            double rootHeight = mobileRoot.Bounds.Height;
            if (rootHeight <= 0) {
                return LoadedSheetHeight;
            }

            double minimumHeight = hasLoadedDocument ? LoadedMinimumSheetHeight : EmptyMinimumSheetHeight;
            return Math.Max(minimumHeight, rootHeight - BottomSurfaceExtension() - TopControlClearance());
        }

        /// <summary>
        /// Gets the extra bottom height used to let the sheet surface paint behind the home indicator.
        /// </summary>
        /// <returns>The bottom safe-area extension.</returns>
        private double BottomSurfaceExtension()
        {
            return Math.Max(0, safeAreaPadding.Bottom);
        }

        /// <summary>
        /// Gets the top clearance needed to keep the floating map controls usable.
        /// </summary>
        /// <returns>The clearance from the top edge.</returns>
        private double TopControlClearance()
        {
            return Math.Max(SheetTopClearance, safeAreaPadding.Top + 58);
        }

        /// <summary>
        /// Updates mobile labels when the selected course changes.
        /// </summary>
        /// <param name="sender">The view model.</param>
        /// <param name="e">The property change details.</param>
        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainWindowViewModel.SelectedTabIndex)) {
                RefreshMobileState();
                ApplyHeadingModeAfterSelectionChanged();
            }
        }

        /// <summary>
        /// Updates mobile labels when the course list changes.
        /// </summary>
        /// <param name="sender">The tab collection.</param>
        /// <param name="e">The collection change details.</param>
        private void TabNames_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RefreshMobileState();
        }

        /// <summary>
        /// Refreshes highlights after a description-row tap changes selection.
        /// </summary>
        /// <param name="sender">The description view model.</param>
        /// <param name="e">The property change details.</param>
        private void DescriptionViewerViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DescriptionViewerViewModel.Selection)) {
                Dispatcher.UIThread.Post(UpdateAfterSelectionChanged);
            }
        }

        /// <summary>
        /// Refreshes highlights and selection-dependent heading after a selection change.
        /// </summary>
        private void UpdateAfterSelectionChanged()
        {
            UpdateAfterControllerInteraction();
            ApplyHeadingModeAfterSelectionChanged();
        }

        /// <summary>
        /// Refreshes highlights and map framing after a description-row selection.
        /// </summary>
        private void UpdateAfterDescriptionSelection()
        {
            UpdateAfterControllerInteraction();
            ApplyHeadingModeAfterSelectionChanged();
            FocusMapOnSelection();
        }

        /// <summary>
        /// Applies device-heading updates on the UI thread.
        /// </summary>
        /// <param name="sender">The heading service.</param>
        /// <param name="e">The event arguments.</param>
        private void HeadingService_HeadingChanged(object? sender, EventArgs e)
        {
            if (headingMode == HeadingMode.CurrentBearingUp) {
                Dispatcher.UIThread.Post(ApplyCurrentDeviceHeading);
            }
        }

        /// <summary>
        /// Updates the status text and load-button state.
        /// </summary>
        /// <param name="pair">The current document pair, if any.</param>
        /// <param name="message">Status message to display.</param>
        private void UpdateStatus(MobileDocumentPair? pair, string message)
        {
            string eventName = pair?.EventDisplayName ?? "No Purple Pen file";
            string mapName = pair?.MapDisplayName ?? "No map file";
            statusText.Text = message + Environment.NewLine + eventName + " / " + mapName;
            loadButton.IsEnabled = !string.IsNullOrEmpty(pair?.EventLocalPath);
            RefreshMobileState();
        }

        /// <summary>
        /// Infers a Purple Pen map type from a file extension.
        /// </summary>
        /// <param name="path">The local map path.</param>
        /// <returns>The inferred map type, or None if unknown.</returns>
        private static MapType InferMapType(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();

            switch (extension) {
            case ".ocd":
            case ".omap":
            case ".xmap":
                return MapType.OCAD;

            case ".pdf":
                return MapType.PDF;

            case ".bmp":
            case ".gif":
            case ".jpg":
            case ".jpeg":
            case ".png":
            case ".tif":
            case ".tiff":
                return MapType.Bitmap;

            default:
                return MapType.None;
            }
        }
    }
}
