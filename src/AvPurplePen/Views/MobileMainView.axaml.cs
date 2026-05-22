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

        private const double LoadedSheetHeight = 245;
        private const double EmptySheetHeight = 330;
        private const double LoadedMinimumSheetHeight = 132;
        private const double EmptyMinimumSheetHeight = 290;
        private const double SheetTopClearance = 70;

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
        /// Opens course selection from the course name box in the description sheet.
        /// </summary>
        /// <param name="sender">The description viewer.</param>
        /// <param name="e">The event arguments.</param>
        private void DescriptionViewer_CourseNameTapped(object? sender, EventArgs e)
        {
            ShowCoursePicker(descriptionViewer);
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
        /// Updates mobile-only labels and visibility from the current app state.
        /// </summary>
        private void RefreshMobileState()
        {
            descriptionViewer.IsVisible = hasLoadedDocument;
            emptyPanel.IsVisible = !hasLoadedDocument;
            SetSheetHeight(requestedSheetHeight, false);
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

            StackPanel panel = new StackPanel {
                Width = 250,
                Spacing = 6,
                Margin = new Thickness(4)
            };

            for (int i = 0; i < viewModel.TabNames.Count; i++) {
                int courseIndex = i;
                Button button = CreateFlyoutButton(viewModel.TabNames[i]);
                if (courseIndex == viewModel.SelectedTabIndex) {
                    button.FontWeight = FontWeight.Bold;
                }

                button.Click += (buttonSender, buttonArgs) => {
                    viewModel.SelectedTabIndex = courseIndex;
                    courseFlyout?.Hide();
                    UpdateAfterControllerInteraction();
                    RevealSheetForSelection();
                };

                panel.Children.Add(button);
            }

            courseFlyout = new Flyout {
                Content = panel
            };
            courseFlyout.ShowAt(anchor);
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
                Dispatcher.UIThread.Post(UpdateAfterControllerInteraction);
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
