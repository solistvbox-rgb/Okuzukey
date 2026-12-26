using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Finds the OPF/NFO files that belong to a book.
    /// </summary>
    /// <remarks>
    /// A file named like the book (<c>[book].opf</c>, <c>[book].nfo</c>) always wins. The generic names
    /// (<c>metadata.opf</c>, <c>book.nfo</c>, ...) say nothing about <em>which</em> book they describe,
    /// so they are only used if the book is alone in its folder; otherwise every volume of a series
    /// folder would get the same title and description. Several formats of the same book
    /// (<c>Title.epub</c> + <c>Title.pdf</c>, as Calibre stores them) count as one book.
    /// </remarks>
    internal static class SidecarFiles
    {
        private static readonly string[] GenericOpfFileNames = { "metadata.opf", "content.opf" };

        private static readonly string[] GenericNfoFileNames = { "book.nfo", "metadata.nfo" };

        private static readonly HashSet<string> BookExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cbz", ".cbr", ".cb7", ".cbt", ".epub", ".pdf", ".mobi", ".prc", ".azw", ".azw3", ".kfx", ".fb2", ".djvu", ".lit"
        };

        /// <summary>Full paths of the existing OPF files for the item, best match first.</summary>
        public static IEnumerable<string> FindOpfFiles(IFileSystem fileSystem, IDirectoryService directoryService, string itemPath)
        {
            return FindFiles(fileSystem, directoryService, itemPath, ".opf", GenericOpfFileNames);
        }

        /// <summary>Full paths of the existing NFO files for the item, best match first.</summary>
        public static IEnumerable<string> FindNfoFiles(IFileSystem fileSystem, IDirectoryService directoryService, string itemPath)
        {
            return FindFiles(fileSystem, directoryService, itemPath, ".nfo", GenericNfoFileNames);
        }

        /// <summary><c>true</c> if the item's OPF file was written or added after Emby last refreshed the item.</summary>
        public static bool HasNewerOpfFile(IDirectoryService directoryService, BaseItem item)
        {
            return HasNewerFile(directoryService, item, ".opf", GenericOpfFileNames);
        }

        /// <summary><c>true</c> if the item's NFO file was written or added after Emby last refreshed the item.</summary>
        public static bool HasNewerNfoFile(IDirectoryService directoryService, BaseItem item)
        {
            return HasNewerFile(directoryService, item, ".nfo", GenericNfoFileNames);
        }

        /// <summary>
        /// Called for every book in every library scan, so it uses Emby's cached directory listing
        /// and never opens a file. A copied file keeps its old modification date and is recognized by
        /// its creation date. Not every Linux file system has one, so for a folder with a single book
        /// the date of the folder counts too. In a shared folder it does not: every new volume would
        /// read all the others again and overwrite titles edited in Emby.
        /// </summary>
        private static bool HasNewerFile(IDirectoryService directoryService, BaseItem item, string extension, string[] genericNames)
        {
            try
            {
                var itemPath = item?.Path;
                if (directoryService == null || !(item is Book) || string.IsNullOrEmpty(itemPath)
                    || !BookExtensions.Contains(Path.GetExtension(itemPath)))
                {
                    return false;
                }

                var directoryPath = Path.GetDirectoryName(itemPath);
                var candidates = (directoryService.GetFiles(directoryPath) ?? new List<FileSystemMetadata>())
                    .Where(f => f.FullName != null && f.FullName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (candidates.Count == 0)
                {
                    return false;
                }

                var file = FindByName(candidates, Path.GetFileNameWithoutExtension(itemPath) + extension);
                var isShared = IsSharedFolder(directoryService, directoryPath, itemPath);
                if (file == null && !isShared)
                {
                    file = genericNames.Select(name => FindByName(candidates, name)).FirstOrDefault(f => f != null);
                }

                if (file == null)
                {
                    return false;
                }

                var lastHandled = item.DateLastRefreshed > item.DateLastSaved ? item.DateLastRefreshed : item.DateLastSaved;
                return IsNewer(file.LastWriteTimeUtc, lastHandled)
                       || IsNewer(file.CreationTimeUtc, lastHandled)
                       || (!isShared && IsNewer(Directory.GetLastWriteTimeUtc(directoryPath), lastHandled));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return false;
            }
        }

        /// <summary>A date in the future (wrong clock) does not count: it would cause a refresh in every scan until then.</summary>
        private static bool IsNewer(DateTimeOffset fileDate, DateTimeOffset lastHandled)
        {
            return fileDate > lastHandled && fileDate <= DateTimeOffset.UtcNow;
        }

        private static FileSystemMetadata FindByName(IEnumerable<FileSystemMetadata> files, string fileName)
        {
            return files.FirstOrDefault(f => string.Equals(Path.GetFileName(f.FullName), fileName, StringComparison.OrdinalIgnoreCase));
        }

        private static IEnumerable<string> FindFiles(IFileSystem fileSystem, IDirectoryService directoryService, string itemPath, string extension, string[] genericNames)
        {
            if (string.IsNullOrEmpty(itemPath))
            {
                yield break;
            }

            var itemInfo = fileSystem.GetFileSystemInfo(itemPath);
            var directoryInfo = itemInfo.IsDirectory
                ? itemInfo
                : fileSystem.GetDirectoryInfo(Path.GetDirectoryName(itemPath));

            if (directoryInfo == null || !directoryInfo.Exists)
            {
                yield break;
            }

            var directoryPath = directoryInfo.FullName;

            if (!itemInfo.IsDirectory)
            {
                var ownFile = fileSystem.GetFileInfo(Path.Combine(directoryPath, Path.GetFileNameWithoutExtension(itemPath) + extension));
                if (ownFile.Exists)
                {
                    yield return ownFile.FullName;
                }
            }

            // The folder is only listed if a generic file exists at all.
            bool? isShared = null;
            foreach (var genericName in genericNames)
            {
                var genericFile = fileSystem.GetFileInfo(Path.Combine(directoryPath, genericName));
                if (!genericFile.Exists)
                {
                    continue;
                }

                if (isShared == null)
                {
                    isShared = !itemInfo.IsDirectory && IsSharedFolder(directoryService, directoryPath, itemPath);
                }

                if (isShared.Value)
                {
                    yield break;
                }

                yield return genericFile.FullName;
            }
        }

        /// <summary>
        /// <c>true</c> if <paramref name="directoryPath"/> also contains a different book than
        /// <paramref name="itemPath"/>. Uses Emby's directory listing cache, so a folder with hundreds
        /// of volumes is not re-read from a network share for every one of them.
        /// </summary>
        public static bool IsSharedFolder(IDirectoryService directoryService, string directoryPath, string itemPath)
        {
            if (directoryService == null || string.IsNullOrEmpty(directoryPath) || string.IsNullOrEmpty(itemPath)
                || !BookExtensions.Contains(Path.GetExtension(itemPath)))
            {
                return false;
            }

            var ownName = Path.GetFileNameWithoutExtension(itemPath);
            foreach (var file in directoryService.GetFiles(directoryPath) ?? new List<FileSystemMetadata>())
            {
                var fileName = Path.GetFileName(file.FullName);
                if (!string.IsNullOrEmpty(fileName)
                    && !fileName.StartsWith("._", StringComparison.Ordinal)
                    && BookExtensions.Contains(Path.GetExtension(fileName))
                    && !string.Equals(Path.GetFileNameWithoutExtension(fileName), ownName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
