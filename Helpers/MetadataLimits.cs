using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Upper limits for text and list fields taken from metadata files. Far above anything a real
    /// book has, but low enough that a crafted file cannot stall a library scan.
    /// </summary>
    internal static class MetadataLimits
    {
        /// <summary>Longest description that is processed (characters); the rest is cut off.</summary>
        public const int MaxTextLength = 100000;

        /// <summary>Longest title, genre, tag, name or identifier (characters).</summary>
        public const int MaxLineLength = 2000;

        /// <summary>Most genres, tags, studios, people or identifiers taken from one source.</summary>
        public const int MaxListEntries = 500;

        /// <summary>Cuts <paramref name="text"/> to <paramref name="maxLength"/> characters without splitting a surrogate pair.</summary>
        public static string Truncate(string text, int maxLength)
        {
            if (text == null || text.Length <= maxLength)
            {
                return text;
            }

            var length = char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength;
            return text.Substring(0, length);
        }

        /// <summary>
        /// Same as <see cref="XElement.Value"/>, but stops after <see cref="MaxTextLength"/>
        /// characters: for deeply nested elements <c>Value</c> would copy the same text once per level.
        /// </summary>
        public static string GetText(XElement element)
        {
            if (element == null)
            {
                return null;
            }

            var builder = new StringBuilder();
            foreach (var text in element.DescendantNodes().OfType<XText>())
            {
                builder.Append(Truncate(text.Value, MaxTextLength));
                if (builder.Length >= MaxTextLength)
                {
                    break;
                }
            }

            return Truncate(builder.ToString(), MaxTextLength);
        }
    }
}
