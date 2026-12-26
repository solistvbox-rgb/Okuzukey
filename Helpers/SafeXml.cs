using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// The only way this plugin parses XML (OPF, NFO, ComicInfo.xml, EPUB container): DTDs are
    /// ignored, no external resource is ever resolved, and files on disk are size-limited.
    /// </summary>
    /// <remarks>
    /// .NET's default <c>XDocument</c> parsing does process an inline DTD: external entities are
    /// not resolved and an entity bomb is stopped by .NET's built-in 10-million-character limit,
    /// but internal entities are expanded. Real OPF, NFO and
    /// ComicInfo.xml files never need a DTD, so it is ignored altogether
    /// (<see cref="DtdProcessing.Ignore"/> rather than <c>Prohibit</c>, so a file that merely carries
    /// a harmless <c>&lt;!DOCTYPE&gt;</c> line still parses; any entity it would declare is then
    /// undefined and its use is an <see cref="XmlException"/>, i.e. the file is skipped).
    /// </remarks>
    internal static class SafeXml
    {
        private static XmlReaderSettings CreateSettings()
        {
            return new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                CloseInput = false
            };
        }

        /// <summary>
        /// Declares the usual OPF prefixes in advance: some EPUBs use e.g. <c>opf:role</c> without
        /// declaring the prefix, and the whole document would be rejected. A declaration in the
        /// file itself takes precedence.
        /// </summary>
        private static XmlParserContext CreateContext()
        {
            var namespaces = new XmlNamespaceManager(new NameTable());
            namespaces.AddNamespace("opf", "http://www.idpf.org/2007/opf");
            namespaces.AddNamespace("dc", "http://purl.org/dc/elements/1.1/");
            namespaces.AddNamespace("dcterms", "http://purl.org/dc/terms/");
            namespaces.AddNamespace("xsi", "http://www.w3.org/2001/XMLSchema-instance");
            return new XmlParserContext(null, namespaces, null, XmlSpace.None);
        }

        /// <summary>
        /// Deepest element nesting accepted; real files need fewer than ten levels. Loading time grows
        /// with the square of the depth, so a crafted file of a few MB could block the scan for minutes.
        /// </summary>
        private const int MaxDepth = 200;

        /// <summary>Throws <see cref="XmlException"/> as soon as the nesting exceeds <see cref="MaxDepth"/>.</summary>
        private static void CheckDepth(XmlReader reader)
        {
            while (reader.Read())
            {
                if (reader.Depth > MaxDepth)
                {
                    throw new XmlException("The XML elements are nested too deeply.");
                }
            }
        }

        public static XDocument Parse(string text)
        {
            using (var stringReader = new StringReader(text))
            using (var reader = XmlReader.Create(stringReader, CreateSettings(), CreateContext()))
            {
                CheckDepth(reader);
            }

            using (var stringReader = new StringReader(text))
            using (var reader = XmlReader.Create(stringReader, CreateSettings(), CreateContext()))
            {
                return XDocument.Load(reader, LoadOptions.None);
            }
        }

        /// <param name="stream">A seekable stream (file or memory); it is read twice.</param>
        public static XDocument Load(Stream stream)
        {
            var start = stream.Position;
            using (var reader = XmlReader.Create(stream, CreateSettings(), CreateContext()))
            {
                CheckDepth(reader);
            }

            stream.Position = start;
            using (var reader = XmlReader.Create(stream, CreateSettings(), CreateContext()))
            {
                return XDocument.Load(reader, LoadOptions.None);
            }
        }

        /// <summary>
        /// Loads an XML file from disk, refusing files larger than
        /// <see cref="BoundedReader.MaxXmlBytes"/> (a sidecar <c>metadata.opf</c>/<c>.nfo</c> of
        /// several hundred MB would otherwise be read into memory completely).
        /// </summary>
        public static XDocument LoadFile(string path)
        {
            using (var stream = OpenBoundedFile(path))
            {
                return Load(stream);
            }
        }

        /// <summary>Reads a text file from disk with the same size limit as <see cref="LoadFile"/>.</summary>
        public static string ReadAllTextBounded(string path)
        {
            using (var stream = OpenBoundedFile(path))
            {
                return BoundedReader.ReadAllXmlText(stream, BoundedReader.MaxXmlBytes);
            }
        }

        private static FileStream OpenBoundedFile(string path)
        {
            BoundedReader.ThrowIfTooLarge(new FileInfo(path).Length, BoundedReader.MaxXmlBytes);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
    }
}
