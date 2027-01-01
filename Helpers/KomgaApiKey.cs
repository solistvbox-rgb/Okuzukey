using System;
using Emby.Okuzukey.Configuration;
using Emby.Okuzukey.Providers.Remote;
using MediaBrowser.Model.Logging;

namespace Emby.Okuzukey.Helpers
{
    /// <summary>
    /// The rules for the saved Komga API key: it is stored encrypted (see <see cref="SecretProtector"/>),
    /// never shown again, and only ever sent to the address it was saved with.
    /// </summary>
    internal static class KomgaApiKey
    {
        /// <summary>Shown wherever the saved key cannot be decrypted.</summary>
        public const string UnreadableText = "The saved Komga API key can no longer be decrypted (the file secret.key is missing, damaged or a different one). Please enter the API key again in the Okuzukey plugin settings.";

        /// <summary>The API key in plain text, or <c>null</c> if none is saved or it cannot be decrypted.</summary>
        public static string Read(PluginConfiguration config)
        {
            var saved = (config?.KomgaApiKey ?? string.Empty).Trim();
            if (SecretProtector.IsProtected(saved))
            {
                return SecretProtector.Unprotect(saved);
            }

            // Plain text only if the conversion in ProtectSavedKey failed.
            return saved.Length > 0 ? saved : null;
        }

        /// <summary><c>true</c> if a key is saved, but cannot be decrypted.</summary>
        public static bool IsUnreadable(PluginConfiguration config)
        {
            return !string.IsNullOrWhiteSpace(config?.KomgaApiKey) && Read(config) == null;
        }

        /// <summary>
        /// Decides which API key is stored when the settings are saved. Runs on the server, because the
        /// settings can also be saved without the settings page (Emby's plugin configuration API).
        /// </summary>
        /// <param name="updated">The settings to save; <c>KomgaApiKey</c> is replaced by the value to store.</param>
        /// <param name="saved">The current settings.</param>
        /// <exception cref="ArgumentException">The settings must not be saved; the message is shown to the user.</exception>
        public static void ApplySaveRules(PluginConfiguration updated, PluginConfiguration saved)
        {
            var remove = updated.RemoveKomgaApiKey;
            updated.RemoveKomgaApiKey = false;
            if (remove)
            {
                updated.KomgaApiKey = string.Empty;
                return;
            }

            var savedKey = (saved.KomgaApiKey ?? string.Empty).Trim();
            var newKey = (updated.KomgaApiKey ?? string.Empty).Trim();

            // Emby's API hands out the encrypted value, and an old settings page sends it back. That is never a new key.
            if (SecretProtector.IsProtected(newKey))
            {
                if (!string.Equals(newKey, savedKey, StringComparison.Ordinal))
                {
                    throw new ArgumentException("The settings were not saved: the Komga API key field contains an encrypted value that is not the saved one. Please reload the page and enter the API key from Komga, or leave the field empty to keep the saved key.");
                }

                newKey = string.Empty;
            }

            if (newKey.Length > 0)
            {
                try
                {
                    updated.KomgaApiKey = ProtectVerified(newKey);
                }
                catch (Exception ex)
                {
                    throw new ArgumentException("The settings were not saved: the Komga API key could not be encrypted. " + ExceptionText.Describe(ex));
                }

                return;
            }

            // Without this, saving another address would send the saved key there in plain text. An empty
            // address keeps the key, but afterwards every address is a different one.
            if (savedKey.Length > 0 && !string.IsNullOrWhiteSpace(updated.KomgaBaseUrl) && !IsSameAddress(updated.KomgaBaseUrl, saved.KomgaBaseUrl))
            {
                throw new ArgumentException("The settings were not saved: the Komga server URL differs from the saved one. Please enter the API key again, or tick \"Remove saved API key\".");
            }

            updated.KomgaApiKey = savedKey;
        }

        /// <summary>
        /// Encrypts an API key that an older version saved in plain text. The plain text is only replaced
        /// after the encrypted value was decrypted successfully; if anything fails, it stays in use.
        /// </summary>
        public static void ProtectSavedKey(Plugin plugin, ILogger logger)
        {
            var config = plugin.Configuration;
            var plain = (config.KomgaApiKey ?? string.Empty).Trim();
            if (SecretProtector.IsProtected(plain))
            {
                if (config.EnableKomga && IsUnreadable(config))
                {
                    logger.Warn("[Okuzukey] {0}", UnreadableText);
                }

                return;
            }

            if (plain.Length == 0)
            {
                return;
            }

            var original = config.KomgaApiKey;
            try
            {
                config.KomgaApiKey = ProtectVerified(plain);
                plugin.SaveConfiguration();
                logger.Info("[Okuzukey] The saved Komga API key is now stored encrypted.");
            }
            catch (Exception ex)
            {
                config.KomgaApiKey = original;
                logger.Warn("[Okuzukey] The saved Komga API key could not be encrypted and is still stored in plain text; trying again at the next start. {0}", ExceptionText.Describe(ex));
            }
        }

        /// <summary>
        /// Same server and path, despite different spelling (upper/lower case of the host, default port,
        /// trailing slash or <c>/api</c>). <c>http</c> and <c>https</c> are different addresses.
        /// </summary>
        public static bool IsSameAddress(string a, string b)
        {
            a = KomgaProvider.NormalizeBaseUrl(a ?? string.Empty);
            b = KomgaProvider.NormalizeBaseUrl(b ?? string.Empty);
            if (string.Equals(a, b, StringComparison.Ordinal))
            {
                return true;
            }

            return KomgaProvider.IsValidBaseUrl(a)
                   && KomgaProvider.IsValidBaseUrl(b)
                   && string.Equals(ServerAndPath(a), ServerAndPath(b), StringComparison.Ordinal);
        }

        private static string ServerAndPath(string url)
        {
            return new Uri(url).GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped).TrimEnd('/');
        }

        private static string ProtectVerified(string plain)
        {
            var value = SecretProtector.Protect(plain);
            if (!string.Equals(SecretProtector.Unprotect(value), plain, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The encrypted value could not be read back.");
            }

            return value;
        }
    }
}
