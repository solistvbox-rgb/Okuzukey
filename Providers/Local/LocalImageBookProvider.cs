using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Emby.Okuzukey.Helpers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Logging;

namespace Emby.Okuzukey.Providers.Local
{
    /// <summary>
    /// Local image provider that reads a cover image for a book from its directory and
    /// provides it as the primary image (<see cref="ImageType.Primary"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The book's directory (<see cref="BaseItem.ContainingFolderPath"/>) is searched for the
    /// following file names, in exactly this order; the first match wins: <c>[book].jpg</c>,
    /// <c>[book].jpeg</c>, <c>[book].png</c>, then - only if the folder contains no other book -
    /// <c>cover.jpg</c>, <c>cover.png</c>, <c>cover.jpeg</c>, <c>folder.jpg</c>,
    /// <c>folder.png</c>, <c>poster.jpg</c>, <c>poster.png</c>, <c>front.jpg</c>,
    /// <c>front.png</c>.
    /// </para>
    /// <para>
    /// <see cref="ILocalImageProvider"/> is only a marker interface; Emby calls <c>GetImages</c>
    /// through <see cref="ILocalImageFileProvider"/>.
    /// </para>
    /// <para>
    /// The low <see cref="Order"/> value gives a local cover precedence over all other covers.
    /// Missing files, unreadable directories or permission problems only lead to an empty list.
    /// </para>
    /// </remarks>
    public class LocalImageBookProvider : ILocalImageProvider, ILocalImageFileProvider, IHasOrder
    {
        /// <summary>
        /// Candidate file names for the book cover, in priority order. The first
        /// existing match is used, all others are ignored.
        /// </summary>
        private static readonly string[] CandidateFileNames =
        {
            "cover.jpg",
            "cover.png",
            "cover.jpeg",
            "folder.jpg",
            "folder.png",
            "poster.jpg",
            "poster.png",
            "front.jpg",
            "front.png"
        };

        /// <summary>Extensions of a cover file named like the book itself, checked before <see cref="CandidateFileNames"/>.</summary>
        private static readonly string[] OwnCoverExtensions = { ".jpg", ".jpeg", ".png" };

        private readonly ILogger _logger;

        /// <summary>
        /// Initializes a new instance of <see cref="LocalImageBookProvider"/>.
        /// </summary>
        /// <param name="logger">Logger injected by Emby, named for this provider.</param>
        public LocalImageBookProvider(ILogger logger)
        {
            _logger = FilteredLogger.Wrap(logger ?? throw new ArgumentNullException(nameof(logger)));
        }

        /// <inheritdoc />
        public string Name => "Okuzukey Local Cover";

        /// <summary>
        /// Low order value, so that a local cover takes precedence over embedded and Komga covers.
        /// </summary>
        public int Order => 0;

        /// <inheritdoc />
        public bool Supports(BaseItem item)
        {
            return item is Book;
        }

        /// <inheritdoc />
        public List<LocalImageInfo> GetImages(
            BaseItem item,
            LibraryOptions libraryOptions,
            IDirectoryService directoryService,
            CancellationToken cancellationToken)
        {
            var results = new List<LocalImageInfo>();

            if (item == null)
            {
                return results;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var directoryPath = item.ContainingFolderPath;
                if (string.IsNullOrEmpty(directoryPath))
                {
                    _logger.Debug("[Okuzukey] Cannot determine a directory for '{0}', skipping cover search.", item.Path);
                    return results;
                }

                // [book].jpg/.jpeg/.png belongs to exactly this book. The generic names would give
                // every volume of a series folder the same cover, so they are only used if the
                // book is alone in its folder.
                var ownName = string.IsNullOrEmpty(item.Path) ? null : Path.GetFileNameWithoutExtension(item.Path);
                var candidateNames = OwnCoverExtensions.Where(e => !string.IsNullOrEmpty(ownName)).Select(e => ownName + e);
                if (!SidecarFiles.IsSharedFolder(directoryService, directoryPath, item.Path))
                {
                    candidateNames = candidateNames.Concat(CandidateFileNames);
                }

                foreach (var candidateName in candidateNames)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    FileSystemMetadata candidateFile;
                    try
                    {
                        candidateFile = directoryService.GetFile(directoryPath, candidateName, false);
                    }
                    catch (Exception ex)
                    {
                        // Single file lookup failed (e.g. permission problem when
                        // accessing exactly this file) -> skip it and continue with the next
                        // candidate instead of aborting the whole search.
                        _logger.Warn(
                            "[Okuzukey] Could not check '{0}' in '{1}': {2}",
                            candidateName,
                            directoryPath,
                            ExceptionText.Describe(ex));
                        continue;
                    }

                    if (candidateFile != null && candidateFile.Exists && !candidateFile.IsDirectory)
                    {
                        results.Add(new LocalImageInfo
                        {
                            FileInfo = candidateFile,
                            Type = ImageType.Primary
                        });

                        _logger.Debug("[Okuzukey] Local cover found: '{0}'.", candidateFile.FullName);

                        // First match in priority order wins.
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Deliberately caught broadly: a problem during the cover search must under
                // no circumstances abort the library scan.
                _logger.ErrorException("[Okuzukey] Unexpected error during cover search for '{0}'.", ex, item.Path);
            }

            return results;
        }
    }
}
