using System;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Converts an overview/description that arrives as HTML (or with Markdown heading leftovers)
    /// into plain text before it is handed to Emby, which displays <c>Overview</c> as plain text.
    /// </summary>
    /// <remarks>
    /// A Calibre-managed EPUB stores its description as HTML in <c>dc:description</c>
    /// (XML-escaped in the OPF, so it arrives as literal
    /// <c>&lt;div&gt;&lt;p class="description"&gt;...&lt;/p&gt;&lt;/div&gt;</c> after parsing), and
    /// Emby's book overview list would show those raw tags. Deliberately conservative and dependency-free:
    /// only well-formed-looking tags (<c>&lt;name ...&gt;</c>/<c>&lt;/name&gt;</c>) are removed, so a
    /// stray "a &lt; b" in real text survives.
    /// </remarks>
    internal static class OverviewCleaner
    {
        private static readonly Regex LineBreakTagPattern = new Regex(@"<\s*br\s*(?:/\s*)?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex BlockEndTagPattern = new Regex(@"<\s*/\s*(p|div|li|h[1-6]|tr|blockquote)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex AnyWhitespacePattern = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>
        /// Upper bound for strip/decode rounds. Each round can only unwrap one level of entity
        /// encoding, so this covers text encoded up to this many times; anything deeper stays as
        /// visible entity text (<c>&amp;lt;...</c>), which is harmless.
        /// </summary>
        private const int MaxStripRounds = 5;

        private static readonly Regex MarkdownHeadingPattern = new Regex(@"^[ \t]*#{1,6}[ \t]+", RegexOptions.Multiline | RegexOptions.Compiled);

        private static readonly Regex HorizontalWhitespacePattern = new Regex(@"[ \t ]+", RegexOptions.Compiled);

        private static readonly Regex ExcessNewlinesPattern = new Regex(@"\n{3,}", RegexOptions.Compiled);

        /// <summary>
        /// Returns <paramref name="text"/> as plain text: block/line-break tags become newlines,
        /// all other tags are dropped, HTML entities are decoded, leading Markdown heading markers
        /// (<c>## </c>) are removed, and whitespace is normalized. <c>null</c>/blank input is
        /// returned unchanged.
        /// </summary>
        public static string ToPlainText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            var result = StripMarkup(MetadataLimits.Truncate(text, MetadataLimits.MaxTextLength).Replace("\r\n", "\n").Replace('\r', '\n'));

            result = MarkdownHeadingPattern.Replace(result, string.Empty);
            result = HorizontalWhitespacePattern.Replace(result, " ");

            var lines = result.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                lines[i] = lines[i].Trim();
            }

            result = string.Join("\n", lines);
            result = ExcessNewlinesPattern.Replace(result, "\n\n").Trim();

            return result;
        }

        /// <summary>
        /// Plain text for short, single-line fields (title, genre, studio, tag, person name):
        /// same markup removal as <see cref="ToPlainText"/>, then all whitespace (including line
        /// breaks) collapsed to single spaces. <c>null</c>/blank input is returned unchanged.
        /// </summary>
        public static string ToPlainTextLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            return AnyWhitespacePattern.Replace(StripMarkup(MetadataLimits.Truncate(text, MetadataLimits.MaxLineLength)), " ").Trim();
        }

        /// <summary>
        /// Removes tags and decodes entities, repeated until nothing changes any more. Before,
        /// tags were removed once and entities decoded afterwards, so double-encoded markup such as
        /// <c>&amp;lt;img src=x onerror=...&amp;gt;</c> (from a crafted EPUB/NFO/ComicInfo.xml or a
        /// Komga summary) would come out as a real <c>&lt;img onerror&gt;</c> tag in the overview.
        /// Emby's web client filters it, but not every client necessarily does.
        /// </summary>
        private static string StripMarkup(string text)
        {
            var result = RemoveControlCharacters(text);
            for (var round = 0; round < MaxStripRounds; round++)
            {
                var before = result;
                result = RemoveMarkup(result, true);
                result = LineBreakTagPattern.Replace(result, "\n");
                result = BlockEndTagPattern.Replace(result, "\n");
                result = RemoveMarkup(result, false);
                result = RemoveControlCharacters(WebUtility.HtmlDecode(result));

                if (string.Equals(before, result, StringComparison.Ordinal))
                {
                    break;
                }
            }

            // Anything that still looks like a tag after the last round (only possible for text
            // encoded more often than MaxStripRounds) is removed once more without decoding.
            return RemoveMarkup(result, false);
        }

        /// <summary>
        /// Drops invisible control characters (e.g. from <c>&amp;#1;</c>), except line breaks and tabs.
        /// Done before tags are removed, so none can hide inside a tag name.
        /// </summary>
        private static string RemoveControlCharacters(string text)
        {
            var first = 0;
            while (first < text.Length && !IsUnwantedControl(text[first]))
            {
                first++;
            }

            if (first == text.Length)
            {
                return text;
            }

            var builder = new StringBuilder(text, 0, first, text.Length);
            for (var i = first; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    builder.Append('\n');
                }
                else if (!IsUnwantedControl(text[i]))
                {
                    builder.Append(text[i]);
                }
            }

            return builder.ToString();
        }

        private static bool IsUnwantedControl(char c)
        {
            return char.IsControl(c) && c != '\n' && c != '\t';
        }

        /// <summary>
        /// Removes either comments, <c>&lt;!DOCTYPE&gt;</c>/<c>&lt;![CDATA[</c> markers and processing
        /// instructions (<paramref name="special"/>), or ordinary tags (<c>&lt;name ...&gt;</c>/
        /// <c>&lt;/name&gt;</c>). Written as a scanner instead of a regular expression because a pattern
        /// like <c>&lt;!--.*?--&gt;</c> searches to the end of the text again for every unclosed
        /// <c>&lt;!--</c>, so a crafted description of a few hundred KB blocked the scan for minutes.
        /// Here each closing marker is searched past the end at most once.
        /// </summary>
        private static string RemoveMarkup(string text, bool special)
        {
            var next = text.IndexOf('<');
            if (next < 0)
            {
                return text;
            }

            var builder = new StringBuilder(text.Length);
            var noCommentEnd = false;
            var noInstructionEnd = false;
            var noTagEnd = false;
            var position = 0;

            while (next >= 0)
            {
                var end = -1;
                if (special)
                {
                    if (StartsWithAt(text, next, "<!--"))
                    {
                        end = FindEnd(text, "-->", next + 4, ref noCommentEnd);
                    }

                    if (end < 0 && StartsWithAt(text, next, "<!"))
                    {
                        end = FindEnd(text, ">", next + 2, ref noTagEnd);
                    }
                    else if (end < 0 && StartsWithAt(text, next, "<?"))
                    {
                        end = FindEnd(text, "?>", next + 2, ref noInstructionEnd);
                    }
                }
                else
                {
                    var nameIndex = StartsWithAt(text, next, "</") ? next + 2 : next + 1;
                    if (nameIndex < text.Length && IsAsciiLetter(text[nameIndex]))
                    {
                        end = FindEnd(text, ">", nameIndex + 1, ref noTagEnd);
                    }
                }

                if (end < 0)
                {
                    // Not markup (a stray "<") - keep it.
                    end = next + 1;
                    builder.Append(text, position, end - position);
                }
                else
                {
                    builder.Append(text, position, next - position);
                }

                position = end;
                next = position < text.Length ? text.IndexOf('<', position) : -1;
            }

            return builder.Append(text, position, text.Length - position).ToString();
        }

        /// <summary>Index after <paramref name="marker"/>, or -1; <paramref name="exhausted"/> remembers that there is none left.</summary>
        private static int FindEnd(string text, string marker, int start, ref bool exhausted)
        {
            if (exhausted || start > text.Length)
            {
                return -1;
            }

            var index = text.IndexOf(marker, start, StringComparison.Ordinal);
            if (index < 0)
            {
                exhausted = true;
                return -1;
            }

            return index + marker.Length;
        }

        private static bool StartsWithAt(string text, int index, string value)
        {
            return string.CompareOrdinal(text, index, value, 0, value.Length) == 0;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }
    }
}
