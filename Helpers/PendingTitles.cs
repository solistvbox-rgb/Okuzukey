using System;
using System.Collections.Concurrent;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Titles guessed from a comic's file name, kept until Komga has been asked.
    /// </summary>
    /// <remarks>
    /// Emby runs the local readers first and never lets a remote provider replace a title they found.
    /// A mere guess would therefore win over the real title in Komga. If Komga is used for the library,
    /// <c>ComicInfoProvider</c> leaves the guess here instead, and <c>KomgaProvider</c>, which runs
    /// right after it for the same book, only uses it if Komga has no data.
    /// </remarks>
    internal static class PendingTitles
    {
        private const int MaxEntries = 1000;

        private static readonly ConcurrentDictionary<string, string> Titles = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        public static void Add(string path, string title)
        {
            if (Titles.Count >= MaxEntries)
            {
                // Only possible if the remote providers were never called for these books.
                Titles.Clear();
            }

            Titles[path] = title;
        }

        /// <summary>Returns and forgets the title for the path, or <c>null</c>.</summary>
        public static string Take(string path)
        {
            return !string.IsNullOrEmpty(path) && Titles.TryRemove(path, out var title) ? title : null;
        }
    }
}
