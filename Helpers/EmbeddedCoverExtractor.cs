using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using MediaBrowser.Model.Logging;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Result of <see cref="EmbeddedCoverExtractor.ExtractFromPath"/>: the extracted cover image
    /// bytes plus a best-guess content type.
    /// </summary>
    internal sealed class EmbeddedCoverResult
    {
        public byte[] Bytes { get; set; }

        public string ContentType { get; set; }
    }

    /// <summary>
    /// Extracts the cover image embedded directly inside a <c>.cbz</c>/<c>.cbr</c> comic archive
    /// or a <c>.epub</c> e-book, used by <c>Providers/Local/EmbeddedCoverImageProvider.cs</c> (see
    /// its remarks for why this needs its own plugin-hosted proxy endpoint rather than a plain local image file).
    /// </summary>
    internal static class EmbeddedCoverExtractor
    {
        /// <summary>Purpose string for <see cref="ProxyUrlSigner"/> signatures over a file path.</summary>
        public const string SignaturePurpose = "embedded-cover";

        private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"
        };

        /// <summary>
        /// File extensions this extractor supports, used by
        /// <see cref="Providers.Local.EmbeddedCoverImageProvider"/> to decide whether to offer a
        /// candidate image at all, without doing any archive I/O yet.
        /// </summary>
        public static readonly HashSet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cbz", ".cbr", ".epub"
        };

        /// <summary>
        /// Extracts the cover image from <paramref name="path"/> based on its extension. Returns
        /// <c>null</c> (never throws, except on cooperative cancellation - there is none here
        /// since this is pure local file I/O) if the extension is unsupported, the file could not
        /// be opened, or no cover image could be identified inside it.
        /// </summary>
        public static EmbeddedCoverResult ExtractFromPath(string path, ILogger logger)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            try
            {
                var extension = Path.GetExtension(path);
                EmbeddedCoverResult result = null;
                if (string.Equals(extension, ".cbz", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extension, ".cbr", StringComparison.OrdinalIgnoreCase))
                {
                    result = ComicArchive.IsRar(path) ? ExtractFromRar(path, logger) : ExtractFromZip(path, logger);
                }
                else if (string.Equals(extension, ".epub", StringComparison.OrdinalIgnoreCase))
                {
                    result = ExtractFromEpub(path, logger);
                }

                return result;
            }
            catch (InvalidDataException ex)
            {
                // Corrupt archive or an entry above BoundedReader's size limit - an expected,
                // file-specific condition, not a plugin error.
                logger?.Warn("[Okuzukey] No embedded cover read from '{0}': {1}", path, ExceptionText.Describe(ex));
                return null;
            }
            catch (Exception ex)
            {
                // Deliberately caught broadly: a corrupt/unsupported archive, or a malformed
                // EPUB container/OPF, must never propagate as an error - just no cover found.
                logger?.ErrorException("[Okuzukey] Unexpected error extracting an embedded cover from '{0}'.", ex, path);
                return null;
            }
        }

        /// <summary>How many candidates are tried before giving up on a file.</summary>
        private const int MaxCandidates = 5;

        /// <summary>
        /// Returns the first of <paramref name="candidates"/> that really is a JPEG/PNG/GIF/WebP/BMP
        /// image (checked by <see cref="ImageSniffer"/>, which also sets the content type), so an EPUB
        /// whose manifest declares an SVG/XHTML "cover" with a script cannot have it served by the
        /// unauthenticated cover proxy. An unusable candidate (wrong content, too large, damaged) does
        /// not cost the book its cover: the next one is tried. If all fail with an error, the last
        /// error is rethrown for the caller to log.
        /// </summary>
        private static EmbeddedCoverResult ReadFirstImage<T>(IEnumerable<T> candidates, Func<T, long> getSize, Func<T, Stream> open, string path, ILogger logger)
        {
            Exception lastError = null;
            var tried = 0;

            foreach (var candidate in candidates.Take(MaxCandidates))
            {
                tried++;
                try
                {
                    BoundedReader.ThrowIfTooLarge(getSize(candidate), BoundedReader.MaxImageBytes);
                    using (var stream = open(candidate))
                    {
                        var bytes = BoundedReader.ReadAllBytes(stream, BoundedReader.MaxImageBytes);
                        var contentType = ImageSniffer.DetectContentType(bytes);
                        if (contentType != null)
                        {
                            return new EmbeddedCoverResult { Bytes = bytes, ContentType = contentType };
                        }
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastError != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(lastError).Throw();
            }

            if (tried > 0)
            {
                logger?.Warn("[Okuzukey] The embedded cover of '{0}' is not a JPEG/PNG/GIF/WebP/BMP image; ignored.", path);
            }

            return null;
        }

        /// <summary>
        /// First image entry, sorted by name (the same "lowest-sorting page is the cover"
        /// convention comic readers/Komga itself use).
        /// </summary>
        private static EmbeddedCoverResult ExtractFromZip(string path, ILogger logger)
        {
            using (var archive = ZipFile.OpenRead(path))
            {
                var entries = archive.Entries
                    .Where(e => IsImageFile(e.FullName))
                    .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase);

                return ReadFirstImage(entries, e => e.Length, e => e.Open(), path, logger);
            }
        }

        /// <summary>Same "first image, sorted by name" convention as <see cref="ExtractFromZip"/>.</summary>
        private static EmbeddedCoverResult ExtractFromRar(string path, ILogger logger)
        {
            using (var archive = ComicArchive.OpenRar(path))
            {
                var entries = archive.Entries
                    .Where(e => !e.IsDirectory && IsImageFile(e.Key))
                    .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase);

                return ReadFirstImage(entries, e => e.Size, e => e.OpenEntryStream(), path, logger);
            }
        }

        /// <summary>
        /// Proper EPUB cover resolution via the package's own manifest, not a naming guess:
        /// <c>META-INF/container.xml</c> points to the OPF file, whose <c>&lt;manifest&gt;</c>
        /// declares the cover either as an EPUB3 <c>properties="cover-image"</c> item or (EPUB2)
        /// via a <c>&lt;meta name="cover" content="ID"/&gt;</c> pointing at a manifest item id.
        /// </summary>
        private static EmbeddedCoverResult ExtractFromEpub(string path, ILogger logger)
        {
            var opf = EpubHelper.LoadOpfDocument(path);
            if (opf == null)
            {
                return null;
            }

            // Manifest hrefs are relative to the OPF file's own directory, not the EPUB root,
            // and may be percent-encoded (e.g. spaces as %20) per the OPF spec.
            var opfDirectory = EpubHelper.GetZipDirectory(opf.OpfPath);
            var coverPaths = FindCoverHrefs(opf.OpfDocument)
                .Where(href => !string.IsNullOrWhiteSpace(href))
                .Select(href => EpubHelper.CombineZipPath(opfDirectory, Uri.UnescapeDataString(href)))
                .Distinct(StringComparer.Ordinal);

            using (var archive = ZipFile.OpenRead(path))
            {
                var entries = coverPaths.Select(archive.GetEntry).Where(e => e != null);
                return ReadFirstImage(entries, e => e.Length, e => e.Open(), path, logger);
            }
        }

        /// <summary>All possible cover hrefs from the manifest, most reliable first.</summary>
        private static IEnumerable<string> FindCoverHrefs(XDocument opfDoc)
        {
            var manifestItems = opfDoc.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, "item", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // EPUB3: <item properties="cover-image" href="..."/> (properties is a space-separated
            // list, so "cover-image" could appear alongside other property tokens).
            var epub3Covers = manifestItems.Where(e =>
                (e.Attribute("properties")?.Value ?? string.Empty)
                    .Split(' ')
                    .Contains("cover-image", StringComparer.OrdinalIgnoreCase));

            // EPUB2: <meta name="cover" content="ID"/> in <metadata>, ID resolved against the
            // manifest item with a matching id.
            var coverId = opfDoc.Descendants()
                .FirstOrDefault(e =>
                    string.Equals(e.Name.LocalName, "meta", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(e.Attribute("name")?.Value, "cover", StringComparison.OrdinalIgnoreCase))
                ?.Attribute("content")?.Value;

            var epub2Covers = string.IsNullOrWhiteSpace(coverId)
                ? Enumerable.Empty<XElement>()
                : manifestItems.Where(e => string.Equals(e.Attribute("id")?.Value, coverId, StringComparison.OrdinalIgnoreCase));

            return epub3Covers
                .Concat(epub2Covers)
                .Concat(FindCoversByNamingConvention(manifestItems))
                .Select(e => e.Attribute("href")?.Value);
        }

        /// <summary>
        /// Third, non-spec-mandated fallback for an EPUB that declares its cover via neither
        /// EPUB3's <c>properties="cover-image"</c> nor EPUB2's <c>&lt;meta name="cover"&gt;</c> -
        /// just an image manifest item whose <c>id</c> or file name happens to contain "cover", a
        /// convention several EPUB readers also fall back to. Needed e.g. for a Sigil-edited EPUB with
        /// <c>&lt;item href="Images/cover.jpeg" id="cover.jpeg" media-type="image/jpeg"/&gt;</c>
        /// and no cover metadata anywhere in the OPF (not even an empty <c>&lt;guide&gt;</c>
        /// reference).
        /// </summary>
        private static IEnumerable<XElement> FindCoversByNamingConvention(List<XElement> manifestItems)
        {
            return manifestItems
                .Where(e =>
                    (e.Attribute("media-type")?.Value ?? string.Empty).StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                    && (ContainsCover(e.Attribute("id")?.Value) || ContainsCover(e.Attribute("href")?.Value)));
        }

        private static bool ContainsCover(string value)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf("cover", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsImageFile(string entryPath)
        {
            return !string.IsNullOrEmpty(entryPath)
                   && ImageExtensions.Contains(Path.GetExtension(entryPath))
                   && !ComicArchive.IsMacOsSideFile(entryPath);
        }
    }
}
