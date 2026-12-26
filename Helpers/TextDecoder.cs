using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Decodes the bytes of an XML file (NFO, ComicInfo.xml) to text using its byte order mark or the
    /// encoding named in its XML declaration, instead of always assuming UTF-8 (which turns every
    /// umlaut of an ISO-8859-1 file into a replacement character).
    /// </summary>
    internal static class TextDecoder
    {
        private static readonly Regex DeclaredEncodingPattern = new Regex(
            "^\\s*<\\?xml[^>]*?\\sencoding\\s*=\\s*[\"']([A-Za-z0-9._-]{1,40})[\"']",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>The characters Windows-1252 has at 0x80-0x9F, where ISO-8859-1 only has control codes.</summary>
        private const string Windows1252Extra =
            "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F"
            + "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";

        public static string DecodeXml(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            // Byte order mark, or UTF-16 without one ("<" followed/preceded by a zero byte).
            if (StartsWith(bytes, 0xEF, 0xBB, 0xBF))
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }

            if (StartsWith(bytes, 0xFF, 0xFE))
            {
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }

            if (StartsWith(bytes, 0xFE, 0xFF))
            {
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }

            if (StartsWith(bytes, 0x3C, 0x00))
            {
                return Encoding.Unicode.GetString(bytes);
            }

            if (StartsWith(bytes, 0x00, 0x3C))
            {
                return Encoding.BigEndianUnicode.GetString(bytes);
            }

            var match = DeclaredEncodingPattern.Match(Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 512)));
            var declared = match.Success ? match.Groups[1].Value.ToLowerInvariant() : "utf-8";

            if (declared == "iso-8859-1" || declared == "latin1" || declared == "windows-1252" || declared == "cp1252")
            {
                return DecodeWindows1252(bytes);
            }

            // "utf-16"/"unicode" is wrong here (the declaration was readable byte by byte); some .NET
            // tools write it into files that are really UTF-8.
            if (!declared.StartsWith("utf", StringComparison.Ordinal) && declared != "unicode" && declared != "us-ascii")
            {
                try
                {
                    return Encoding.GetEncoding(declared).GetString(bytes);
                }
                catch (ArgumentException)
                {
                    // Not available on this system - try UTF-8 below.
                }
                catch (NotSupportedException)
                {
                    // Same.
                }
            }

            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                // Not valid UTF-8, whatever the file claims: almost always a Western single-byte file.
                return DecodeWindows1252(bytes);
            }
        }

        private static string DecodeWindows1252(byte[] bytes)
        {
            var chars = new char[bytes.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                var b = bytes[i];
                chars[i] = b >= 0x80 && b <= 0x9F ? Windows1252Extra[b - 0x80] : (char)b;
            }

            return new string(chars);
        }

        private static bool StartsWith(byte[] bytes, params byte[] prefix)
        {
            if (bytes.Length < prefix.Length)
            {
                return false;
            }

            for (var i = 0; i < prefix.Length; i++)
            {
                if (bytes[i] != prefix[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
