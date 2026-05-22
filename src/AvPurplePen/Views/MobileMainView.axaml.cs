// MobileMainView.axaml.cs
//
// Root view for the iOS proof-of-concept.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvUtil;
using PurplePen;
using PurplePen.ViewModels;
using System;
using System.Collections.Generic;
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
            UpdateStatus(null, "Choose a Purple Pen file and its map.");
        }

        /// <summary>
        /// Stores the active top level for services that need platform APIs.
        /// </summary>
        /// <param name="e">Visual tree attachment details.</param>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            MobileTopLevelProvider.TopLevel = TopLevel.GetTopLevel(this);
        }

        /// <summary>
        /// Clears the active top level when this root view is detached.
        /// </summary>
        /// <param name="e">Visual tree attachment details.</param>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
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
        /// Forwards pointer movement to the controller so status/highlights stay fresh.
        /// </summary>
        /// <param name="sender">The event source.</param>
        /// <param name="e">The map mouse event.</param>
        private void MapViewer_MouseActivity(object? sender, MapViewer.FancyMouseEventArgs e)
        {
            if (e.FancyAction != MapViewer.FancyMouseAction.Move) {
                return;
            }

            PointF location = Conv.ToPointF(e.WorldLocation);
            viewModel.MapViewerMouseMove(location, mapViewer.PixelSize);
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
                viewModel.UpdateStateOnIdle();
                fitMapWhenReady = true;
                Dispatcher.UIThread.Post(FitMapToContent);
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
        /// Updates the status text and load-button state.
        /// </summary>
        /// <param name="pair">The current document pair, if any.</param>
        /// <param name="message">Status message to display.</param>
        private void UpdateStatus(MobileDocumentPair? pair, string message)
        {
            string eventName = pair?.EventDisplayName ?? "No Purple Pen file";
            string mapName = pair?.MapDisplayName ?? "No map file";
            statusText.Text = message + Environment.NewLine + "Event: " + eventName + Environment.NewLine + "Map: " + mapName;
            loadButton.IsEnabled = !string.IsNullOrEmpty(pair?.EventLocalPath);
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
