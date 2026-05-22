// MobileDocumentStore.cs
//
// Local document import and bookmark metadata for the iOS proof-of-concept.

using Avalonia.Platform.Storage;
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace AvPurplePen
{
    /// <summary>
    /// Persists the current Purple Pen event/map pair as local sandbox copies
    /// plus storage-provider bookmarks back to the user-selected originals.
    /// </summary>
    internal sealed class MobileDocumentStore
    {
        private readonly string documentDirectory;
        private readonly string metadataPath;

        /// <summary>
        /// Creates the store under the platform application data folder.
        /// </summary>
        public MobileDocumentStore()
        {
            string appDataPath = GetDocumentRoot();
            documentDirectory = Path.Combine(appDataPath, "PurplePen", "MobileDocuments");
            metadataPath = Path.Combine(documentDirectory, "bookmarks.json");
        }

        /// <summary>
        /// Gets the local root for imported mobile documents. On iOS this uses
        /// the Documents directory so the files remain visible through file sharing.
        /// </summary>
        /// <returns>The root directory path for mobile document storage.</returns>
        private static string GetDocumentRoot()
        {
            if (OperatingSystem.IsIOS()) {
                string personalPath = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                if (!string.IsNullOrEmpty(personalPath)) {
                    return personalPath;
                }
            }

            string appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appDataPath)) {
                return appDataPath;
            }

            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        /// <summary>
        /// Loads the persisted event/map pair, if one exists.
        /// </summary>
        /// <returns>The current mobile document pair, or null.</returns>
        public async Task<MobileDocumentPair?> LoadAsync()
        {
            if (!File.Exists(metadataPath)) {
                return null;
            }

            await using FileStream stream = new FileStream(metadataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            MobileDocumentPair? pair = await JsonSerializer.DeserializeAsync(stream, MobileDocumentJsonContext.Default.MobileDocumentPair);
            if (pair != null) {
                NormalizeLocalPaths(pair);
            }

            return pair;
        }

        /// <summary>
        /// Imports a selected Purple Pen event file into app storage.
        /// </summary>
        /// <param name="eventFile">The storage-provider file selected by the user.</param>
        /// <returns>The updated mobile document pair.</returns>
        public async Task<MobileDocumentPair> ImportEventAsync(IStorageFile eventFile)
        {
            MobileDocumentPair pair = await LoadAsync() ?? new MobileDocumentPair();
            pair.EventDisplayName = eventFile.Name;
            pair.EventLocalPath = await CopyStorageFileAsync(eventFile);
            pair.EventBookmark = await TrySaveBookmarkAsync(eventFile);
            pair.UpdatedUtc = DateTimeOffset.UtcNow;
            await SaveAsync(pair);
            return pair;
        }

        /// <summary>
        /// Imports a selected map file into app storage.
        /// </summary>
        /// <param name="mapFile">The storage-provider file selected by the user.</param>
        /// <returns>The updated mobile document pair.</returns>
        public async Task<MobileDocumentPair> ImportMapAsync(IStorageFile mapFile)
        {
            MobileDocumentPair pair = await LoadAsync() ?? new MobileDocumentPair();
            pair.MapDisplayName = mapFile.Name;
            pair.MapLocalPath = await CopyStorageFileAsync(mapFile);
            pair.MapBookmark = await TrySaveBookmarkAsync(mapFile);
            pair.UpdatedUtc = DateTimeOffset.UtcNow;
            await SaveAsync(pair);
            return pair;
        }

        /// <summary>
        /// Rebuilds missing local copies from persisted bookmarks when the
        /// platform can reopen them.
        /// </summary>
        /// <param name="storageProvider">The active top-level storage provider.</param>
        /// <param name="pair">The pair to refresh.</param>
        /// <returns>The refreshed pair.</returns>
        public async Task<MobileDocumentPair> RefreshLocalCopiesFromBookmarksAsync(IStorageProvider storageProvider, MobileDocumentPair pair)
        {
            bool changed = false;

            if (!File.Exists(pair.EventLocalPath) && !string.IsNullOrEmpty(pair.EventBookmark)) {
                IStorageFile? eventFile = await storageProvider.OpenFileBookmarkAsync(pair.EventBookmark);
                if (eventFile != null) {
                    pair.EventDisplayName = eventFile.Name;
                    pair.EventLocalPath = await CopyStorageFileAsync(eventFile);
                    changed = true;
                }
            }

            if (!File.Exists(pair.MapLocalPath) && !string.IsNullOrEmpty(pair.MapBookmark)) {
                IStorageFile? mapFile = await storageProvider.OpenFileBookmarkAsync(pair.MapBookmark);
                if (mapFile != null) {
                    pair.MapDisplayName = mapFile.Name;
                    pair.MapLocalPath = await CopyStorageFileAsync(mapFile);
                    changed = true;
                }
            }

            if (changed) {
                pair.UpdatedUtc = DateTimeOffset.UtcNow;
                await SaveAsync(pair);
            }

            return pair;
        }

        /// <summary>
        /// Writes the current pair metadata to disk.
        /// </summary>
        /// <param name="pair">The mobile document pair to persist.</param>
        private async Task SaveAsync(MobileDocumentPair pair)
        {
            Directory.CreateDirectory(documentDirectory);

            await using FileStream stream = new FileStream(metadataPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            await JsonSerializer.SerializeAsync(stream, pair, MobileDocumentJsonContext.Default.MobileDocumentPair);
        }

        /// <summary>
        /// Copies a storage-provider file into the app document directory.
        /// </summary>
        /// <param name="file">The storage-provider file to copy.</param>
        /// <returns>The local sandbox path of the copy.</returns>
        private async Task<string> CopyStorageFileAsync(IStorageFile file)
        {
            Directory.CreateDirectory(documentDirectory);

            string fileName = SanitizeFileName(file.Name);
            string destinationPath = Path.Combine(documentDirectory, fileName);

            await using Stream sourceStream = await file.OpenReadAsync();
            await using FileStream destinationStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            await sourceStream.CopyToAsync(destinationStream);

            return destinationPath;
        }

        /// <summary>
        /// Resolves portable metadata paths against the current app document directory.
        /// </summary>
        /// <param name="pair">The persisted document pair to normalize.</param>
        private void NormalizeLocalPaths(MobileDocumentPair pair)
        {
            pair.EventLocalPath = ResolveLocalPath(pair.EventLocalPath, pair.EventDisplayName);
            pair.MapLocalPath = ResolveLocalPath(pair.MapLocalPath, pair.MapDisplayName);
        }

        /// <summary>
        /// Converts an absolute, relative, or display-name path into a usable local path.
        /// </summary>
        /// <param name="storedPath">The path from metadata.</param>
        /// <param name="displayName">The display name from metadata.</param>
        /// <returns>The resolved path, or the original value when no better path exists.</returns>
        private string? ResolveLocalPath(string? storedPath, string? displayName)
        {
            if (!string.IsNullOrEmpty(storedPath) && Path.IsPathRooted(storedPath) && File.Exists(storedPath)) {
                return storedPath;
            }

            if (!string.IsNullOrEmpty(storedPath) && !Path.IsPathRooted(storedPath)) {
                string relativePath = Path.Combine(documentDirectory, storedPath);
                if (File.Exists(relativePath)) {
                    return relativePath;
                }
            }

            if (!string.IsNullOrEmpty(displayName)) {
                string displayPath = Path.Combine(documentDirectory, SanitizeFileName(displayName));
                if (File.Exists(displayPath)) {
                    return displayPath;
                }
            }

            return storedPath;
        }

        /// <summary>
        /// Saves a storage bookmark when the platform supports it.
        /// </summary>
        /// <param name="file">The storage-provider file to bookmark.</param>
        /// <returns>The bookmark string, or null if unavailable.</returns>
        private static async Task<string?> TrySaveBookmarkAsync(IStorageFile file)
        {
            if (!file.CanBookmark) {
                return null;
            }

            return await file.SaveBookmarkAsync();
        }

        /// <summary>
        /// Removes characters that cannot appear in a local file name.
        /// </summary>
        /// <param name="fileName">The storage-provider display name.</param>
        /// <returns>A safe local file name.</returns>
        private static string SanitizeFileName(string fileName)
        {
            char[] invalidChars = Path.GetInvalidFileNameChars();
            char[] chars = fileName.ToCharArray();
            for (int i = 0; i < chars.Length; i++) {
                if (Array.IndexOf(invalidChars, chars[i]) >= 0) {
                    chars[i] = '_';
                }
            }

            string sanitized = new string(chars);
            if (string.IsNullOrWhiteSpace(sanitized)) {
                sanitized = "document";
            }

            return sanitized;
        }
    }

    /// <summary>
    /// Persisted metadata for the current iOS Purple Pen event/map pair.
    /// </summary>
    internal sealed class MobileDocumentPair
    {
        /// <summary>
        /// User-facing Purple Pen event file name.
        /// </summary>
        public string? EventDisplayName { get; set; }

        /// <summary>
        /// Local sandbox copy of the Purple Pen event file.
        /// </summary>
        public string? EventLocalPath { get; set; }

        /// <summary>
        /// Storage-provider bookmark for the original Purple Pen event file.
        /// </summary>
        public string? EventBookmark { get; set; }

        /// <summary>
        /// User-facing map file name.
        /// </summary>
        public string? MapDisplayName { get; set; }

        /// <summary>
        /// Local sandbox copy of the map file.
        /// </summary>
        public string? MapLocalPath { get; set; }

        /// <summary>
        /// Storage-provider bookmark for the original map file.
        /// </summary>
        public string? MapBookmark { get; set; }

        /// <summary>
        /// Last time this metadata was updated.
        /// </summary>
        public DateTimeOffset UpdatedUtc { get; set; }
    }

    /// <summary>
    /// Source-generated JSON metadata context for trimmed mobile builds.
    /// </summary>
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(MobileDocumentPair))]
    internal sealed partial class MobileDocumentJsonContext : JsonSerializerContext
    {
    }
}
