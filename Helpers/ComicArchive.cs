using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using SharpCompress.Archives.Rar;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Archive type detection and version-independent RAR access for <c>.cbz</c>/<c>.cbr</c> files.
    /// </summary>
    internal static class ComicArchive
    {
        private static readonly Lazy<MethodInfo> OpenMethod = new Lazy<MethodInfo>(FindOpenMethod);

        /// <summary>
        /// Opens a RAR archive with whatever SharpCompress version the running Emby Server ships.
        /// </summary>
        /// <remarks>
        /// SharpCompress renamed <c>RarArchive.Open(string, ReaderOptions)</c> (0.33.0, Emby 4.10) to
        /// <c>OpenArchive(...)</c> (0.50.12, Emby 4.11 beta), so a direct call to either one fails with a
        /// <see cref="MissingMethodException"/> on the other. Only this factory method differs; the
        /// members used on the returned object (<c>Entries</c>, <c>OpenEntryStream</c>) exist in both.
        /// </remarks>
        public static RarArchive OpenRar(string path)
        {
            var method = OpenMethod.Value;
            if (method == null)
            {
                throw new NotSupportedException(
                    "The SharpCompress version of this Emby Server (" + typeof(RarArchive).Assembly.GetName().Version + ") is not supported; RAR archives cannot be read.");
            }

            var arguments = new object[method.GetParameters().Length];
            arguments[0] = path;

            try
            {
                return (RarArchive)method.Invoke(null, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                // Callers (and the log) should see the real error, e.g. a corrupt archive.
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private static MethodInfo FindOpenMethod()
        {
            return typeof(RarArchive)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => (m.Name == "Open" || m.Name == "OpenArchive")
                            && !m.IsGenericMethodDefinition
                            && (typeof(RarArchive).IsAssignableFrom(m.ReturnType) || m.ReturnType.IsAssignableFrom(typeof(RarArchive))))
                .Where(m =>
                {
                    // (string path) or (string path, <reference type, null = defaults>)
                    var parameters = m.GetParameters();
                    return parameters.Length >= 1
                           && parameters.Length <= 2
                           && parameters[0].ParameterType == typeof(string)
                           && parameters.Skip(1).All(p => !p.ParameterType.IsValueType);
                })
                .OrderBy(m => m.GetParameters().Length)
                .FirstOrDefault();
        }

        /// <summary>
        /// <c>true</c> if the file is a RAR archive, <c>false</c> for ZIP. Decided by the first
        /// bytes, since comics are often misnamed (a ZIP called <c>.cbr</c> and vice versa); only if
        /// they are neither, the file extension decides.
        /// </summary>
        public static bool IsRar(string path)
        {
            var header = new byte[4];
            var read = 0;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int n;
                while (read < header.Length && (n = stream.Read(header, read, header.Length - read)) > 0)
                {
                    read += n;
                }
            }

            if (read == 4 && header[0] == (byte)'R' && header[1] == (byte)'a' && header[2] == (byte)'r' && header[3] == (byte)'!')
            {
                return true;
            }

            if (read >= 2 && header[0] == (byte)'P' && header[1] == (byte)'K')
            {
                return false;
            }

            return string.Equals(Path.GetExtension(path), ".cbr", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// <c>true</c> for macOS side files (<c>__MACOSX/...</c>, <c>._name</c>), which carry the name
        /// and extension of a real file but not its content.
        /// </summary>
        public static bool IsMacOsSideFile(string entryPath)
        {
            if (string.IsNullOrEmpty(entryPath))
            {
                return false;
            }

            return entryPath.Split('/', '\\')
                .Any(part => part.StartsWith("._", StringComparison.Ordinal)
                             || string.Equals(part, "__MACOSX", StringComparison.OrdinalIgnoreCase));
        }
    }
}
