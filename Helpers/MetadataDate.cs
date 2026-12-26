using System;
using System.Globalization;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>Parses release dates/years and rejects placeholder and impossible values.</summary>
    internal static class MetadataDate
    {
        /// <summary>
        /// Calibre writes <c>0101-01-01T00:00:00+00:00</c> for "no publication date"; depending on the
        /// time zone it can also come out as the last day of the year 100.
        /// </summary>
        private const int LastPlaceholderYear = 101;

        /// <summary><c>true</c> if <paramref name="year"/> can be a real publication year.</summary>
        public static bool IsPlausibleYear(int year)
        {
            return year > LastPlaceholderYear && year <= 9999;
        }

        /// <summary>
        /// Parses a full date. Returns <c>false</c> if the text is no date;
        /// <paramref name="date"/> is <c>null</c> if it is one, but only a "no date" placeholder.
        /// </summary>
        public static bool TryParse(string text, out DateTime? date)
        {
            date = null;
            if (!DateTime.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed))
            {
                return false;
            }

            if (IsPlausibleYear(parsed.Year))
            {
                date = parsed;
            }

            return true;
        }
    }
}
