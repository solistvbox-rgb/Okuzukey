using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// Encrypts the Komga API key for the configuration XML: AES-256-CBC + HMAC-SHA256 (netstandard2.0
    /// has no AesGcm). Emby's own <c>IEncryptionManager</c> is not used, it only encodes as Base64.
    /// </summary>
    /// <remarks>
    /// The random key lies in a separate file (<see cref="Plugin.SecretKeyFilePath"/>), so somebody who
    /// only sees the XML (e.g. a posted configuration) cannot read the API key. It does not protect
    /// against access to the whole server: the plugin itself needs the API key in plain text.
    /// Format: <c>emby-encrypted:v1:</c> + Base64(IV[16] + ciphertext + HMAC[32] over IV + ciphertext).
    /// </remarks>
    internal static class SecretProtector
    {
        private const string Marker = "emby-encrypted:";
        private const string Prefix = Marker + "v1:";
        private const int KeySize = 32;
        private const int IvSize = 16;
        private const int MacSize = 32;

        private static readonly object Sync = new object();

        /// <summary><c>true</c> for any encrypted value, including one this version cannot decrypt. Never a key a user typed.</summary>
        public static bool IsProtected(string value)
        {
            return value != null && value.TrimStart().StartsWith(Marker, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Encrypts <paramref name="plain"/>. Throws if the key file cannot be read or created.</summary>
        public static string Protect(string plain)
        {
            var key = GetOrCreateKey();
            using (var aes = CreateAes(key))
            using (var hmac = CreateHmac(key))
            {
                aes.GenerateIV();
                using (var encryptor = aes.CreateEncryptor())
                {
                    var data = Encoding.UTF8.GetBytes(plain);
                    var body = aes.IV.Concat(encryptor.TransformFinalBlock(data, 0, data.Length)).ToArray();
                    return Prefix + Convert.ToBase64String(body.Concat(hmac.ComputeHash(body)).ToArray());
                }
            }
        }

        /// <summary>The plain text, or <c>null</c> if the value is damaged or the key file is missing, damaged or a different one.</summary>
        public static string Unprotect(string value)
        {
            try
            {
                if (value == null || !value.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    return null;
                }

                var key = ReadKey();
                var all = Convert.FromBase64String(value.Substring(Prefix.Length));
                if (key == null || all.Length <= IvSize + MacSize)
                {
                    return null;
                }

                var body = all.Take(all.Length - MacSize).ToArray();
                using (var aes = CreateAes(key))
                using (var hmac = CreateHmac(key))
                {
                    if (!FixedTimeEquals(hmac.ComputeHash(body), all.Skip(body.Length).ToArray()))
                    {
                        return null;
                    }

                    aes.IV = body.Take(IvSize).ToArray();
                    using (var decryptor = aes.CreateDecryptor())
                    {
                        return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(body, IvSize, body.Length - IvSize));
                    }
                }
            }
            catch (Exception)
            {
                // Must never fail a library scan; callers ask the user to enter the API key again.
                return null;
            }
        }

        /// <summary>Deletes the key file, and its folder if nothing else is in it. Only used on uninstall.</summary>
        public static void DeleteKey()
        {
            lock (Sync)
            {
                var path = Plugin.Instance.SecretKeyFilePath;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                var folder = Path.GetDirectoryName(path);
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                }
            }
        }

        private static Aes CreateAes(byte[] key)
        {
            var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key.Take(KeySize).ToArray();
            return aes;
        }

        private static HMACSHA256 CreateHmac(byte[] key)
        {
            return new HMACSHA256(key.Skip(KeySize).ToArray());
        }

        private static byte[] ReadKey()
        {
            lock (Sync)
            {
                var path = Plugin.Instance.SecretKeyFilePath;
                if (!File.Exists(path))
                {
                    return null;
                }

                var key = File.ReadAllBytes(path);
                return key.Length == KeySize + MacSize ? key : null;
            }
        }

        private static byte[] GetOrCreateKey()
        {
            lock (Sync)
            {
                var existing = ReadKey();
                if (existing != null)
                {
                    return existing;
                }

                if (Plugin.IsUninstalling)
                {
                    throw new InvalidOperationException("Okuzukey is being uninstalled.");
                }

                var key = new byte[KeySize + MacSize];
                using (var generator = RandomNumberGenerator.Create())
                {
                    generator.GetBytes(key);
                }

                var path = Plugin.Instance.SecretKeyFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, new byte[0]);
                RestrictToOwner(path);
                File.WriteAllBytes(path, key);
                return key;
            }
        }

        /// <summary>
        /// Linux/macOS: only the account Emby runs as may read the file (0600). Some drives do not
        /// support this; the plugin then works without it. On Windows the folder's permissions apply.
        /// </summary>
        private static void RestrictToOwner(string path)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return;
            }

            try
            {
                chmod(path, 0x180); // 0600
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                // No libc under this name: same as a drive without permissions.
            }
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int chmod([MarshalAs(UnmanagedType.LPStr)] string path, int mode);

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }

            var diff = 0;
            for (var i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }

            return diff == 0;
        }
    }
}
