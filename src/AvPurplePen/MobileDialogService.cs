// MobileDialogService.cs
//
// Minimal IDialogService implementation for Avalonia single-view mobile hosts.

using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PurplePen;
using PurplePen.ViewModels;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AvPurplePen
{
    /// <summary>
    /// Provides the subset of dialog behavior needed by the iOS proof-of-concept:
    /// storage-provider file pickers and non-blocking default answers for message boxes.
    /// </summary>
    internal sealed class MobileDialogService : IDialogService
    {
        private readonly Func<TopLevel?> topLevelAccessor;

        /// <summary>
        /// Creates a dialog service backed by the current mobile top level.
        /// </summary>
        /// <param name="topLevelAccessor">Returns the current top level once the root view is attached.</param>
        public MobileDialogService(Func<TopLevel?> topLevelAccessor)
        {
            this.topLevelAccessor = topLevelAccessor;
        }

        /// <summary>
        /// Shows a platform-backed dialog where possible. Custom desktop windows
        /// are not available on iOS, so unsupported dialogs return false.
        /// </summary>
        /// <typeparam name="TViewModel">The dialog ViewModel type.</typeparam>
        /// <param name="viewModel">The configured dialog ViewModel.</param>
        /// <returns>True when the dialog accepted, false when cancelled or unsupported.</returns>
        public async Task<bool> ShowDialogAsync<TViewModel>(TViewModel viewModel) where TViewModel : class
        {
            if (viewModel is FileOpenSingleViewModel fileOpenViewModel) {
                return await ShowFileOpenSingleAsync(fileOpenViewModel);
            }

            if (viewModel is FileSaveViewModel fileSaveViewModel) {
                return await ShowFileSaveAsync(fileSaveViewModel);
            }

            if (viewModel is MessageBoxDialogViewModel messageBoxViewModel) {
                messageBoxViewModel.ChosenButton = ChooseDefaultButton(messageBoxViewModel);
                return messageBoxViewModel.ChosenButton != MessageBoxButton.Cancel &&
                       messageBoxViewModel.ChosenButton != MessageBoxButton.None;
            }

            return false;
        }

        /// <summary>
        /// Returns a no-window dialog handle for long-running operations. It
        /// remains open until the caller closes it, so progress polling does not
        /// interpret the lack of a mobile dialog as user cancellation.
        /// </summary>
        /// <typeparam name="TViewModel">The dialog ViewModel type.</typeparam>
        /// <param name="viewModel">The configured dialog ViewModel.</param>
        /// <param name="disableOwner">Ignored on the single-view mobile host.</param>
        /// <returns>A non-modal handle that completes when closed by the caller.</returns>
        public INonModalDialog<TViewModel> ShowOwnedDialog<TViewModel>(TViewModel viewModel, bool disableOwner)
            where TViewModel : class
        {
            return new MobileDialogHandle<TViewModel>(viewModel);
        }

        /// <summary>
        /// Shows the storage-provider file picker for a single file.
        /// </summary>
        /// <param name="viewModel">The file-open ViewModel.</param>
        /// <returns>True when a file was selected.</returns>
        private async Task<bool> ShowFileOpenSingleAsync(FileOpenSingleViewModel viewModel)
        {
            IStorageProvider? storage = GetStorageProvider();
            if (storage == null) {
                viewModel.SelectedFile = null;
                return false;
            }

            FilePickerOpenOptions options = new FilePickerOpenOptions {
                AllowMultiple = false,
                Title = viewModel.Title,
                FileTypeFilter = ParseFileFilters(viewModel.FileFilters)
            };

            int zeroBasedIndex = viewModel.InitialFileFilterIndex - 1;
            if (zeroBasedIndex >= 0 && zeroBasedIndex < options.FileTypeFilter.Count) {
                options.SuggestedFileType = options.FileTypeFilter[zeroBasedIndex];
            }

            if (viewModel.InitialDirectory != null) {
                options.SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(viewModel.InitialDirectory);
            }

            IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(options);
            if (files.Count == 0) {
                viewModel.SelectedFile = null;
                return false;
            }

            viewModel.SelectedFile = files[0].Path.LocalPath;
            return true;
        }

        /// <summary>
        /// Shows the storage-provider save picker.
        /// </summary>
        /// <param name="viewModel">The file-save ViewModel.</param>
        /// <returns>True when a save target was selected.</returns>
        private async Task<bool> ShowFileSaveAsync(FileSaveViewModel viewModel)
        {
            IStorageProvider? storage = GetStorageProvider();
            if (storage == null) {
                viewModel.SelectedFile = null;
                return false;
            }

            string defaultExtension = viewModel.DefaultExtension ?? "";
            if (defaultExtension.StartsWith('.')) {
                defaultExtension = defaultExtension.Substring(1);
            }

            List<FilePickerFileType> fileTypes = ParseFileFilters(viewModel.FileFilters);

            FilePickerSaveOptions options = new FilePickerSaveOptions {
                Title = viewModel.Title,
                FileTypeChoices = fileTypes,
                DefaultExtension = defaultExtension,
                SuggestedFileName = viewModel.SuggestedFileName,
                ShowOverwritePrompt = viewModel.ShowOverwritePrompt,
            };

            if (viewModel.InitialDirectory != null) {
                options.SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(viewModel.InitialDirectory);
            }

            SaveFilePickerResult result = await storage.SaveFilePickerWithResultAsync(options);
            if (result.File == null) {
                viewModel.SelectedFile = null;
                return false;
            }

            viewModel.SelectedFile = result.File.Path.LocalPath;

            if (result.SelectedFileType != null) {
                int chosenIndex = fileTypes.IndexOf(result.SelectedFileType);
                if (chosenIndex >= 0) {
                    viewModel.FileFilterIndex = chosenIndex + 1;
                }
            }

            return true;
        }

        /// <summary>
        /// Gets the current storage provider, if the mobile root view is attached.
        /// </summary>
        /// <returns>The storage provider, or null before the root view is attached.</returns>
        private IStorageProvider? GetStorageProvider()
        {
            return topLevelAccessor()?.StorageProvider;
        }

        /// <summary>
        /// Parses a Windows-style file filter string into Avalonia file-picker
        /// types without depending on the desktop dialog service.
        /// </summary>
        /// <param name="filterString">Pipe-delimited name/pattern pairs.</param>
        /// <returns>The parsed file picker filters.</returns>
        private static List<FilePickerFileType> ParseFileFilters(string filterString)
        {
            List<FilePickerFileType> filters = new List<FilePickerFileType>();

            if (string.IsNullOrEmpty(filterString)) {
                return filters;
            }

            string[] parts = filterString.Split('|');
            for (int i = 0; i + 1 < parts.Length; i += 2) {
                string name = parts[i];
                string[] patterns = parts[i + 1].Split(';');
                filters.Add(new FilePickerFileType(name) { Patterns = patterns });
            }

            return filters;
        }

        /// <summary>
        /// Chooses a deterministic message-box response for the PoC mobile host.
        /// </summary>
        /// <param name="viewModel">The message-box ViewModel.</param>
        /// <returns>The button to report as chosen.</returns>
        private static MessageBoxButton ChooseDefaultButton(MessageBoxDialogViewModel viewModel)
        {
            if (viewModel.DefaultButton != MessageBoxButton.None) {
                return viewModel.DefaultButton;
            }

            return viewModel.Buttons switch {
                MessageBoxButtons.Ok => MessageBoxButton.Ok,
                MessageBoxButtons.OkCancel => MessageBoxButton.Cancel,
                MessageBoxButtons.YesNo => MessageBoxButton.No,
                MessageBoxButtons.YesNoCancel => MessageBoxButton.Cancel,
                _ => MessageBoxButton.None,
            };
        }

        /// <summary>
        /// Non-modal dialog handle that has no visible window.
        /// </summary>
        /// <typeparam name="TViewModel">The ViewModel type for the logical dialog.</typeparam>
        private sealed class MobileDialogHandle<TViewModel> : INonModalDialog<TViewModel>
            where TViewModel : class
        {
            private readonly TaskCompletionSource closedTaskSource = new TaskCompletionSource();

            /// <summary>
            /// Creates a no-window dialog handle.
            /// </summary>
            /// <param name="viewModel">The ViewModel to expose through the handle.</param>
            public MobileDialogHandle(TViewModel viewModel)
            {
                ViewModel = viewModel;
            }

            /// <summary>
            /// The ViewModel instance backing the logical dialog.
            /// </summary>
            public TViewModel ViewModel { get; }

            /// <summary>
            /// Completes when <see cref="Close"/> is called.
            /// </summary>
            public Task ClosedTask => closedTaskSource.Task;

            /// <summary>
            /// True after this handle is closed by the caller.
            /// </summary>
            public bool ClosedProgrammatically { get; private set; }

            /// <summary>
            /// Closes the logical dialog.
            /// </summary>
            public void Close()
            {
                ClosedProgrammatically = true;
                closedTaskSource.TrySetResult();
            }
        }
    }
}
