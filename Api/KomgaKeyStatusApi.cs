using Emby.Okuzukey.Helpers;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;

namespace Emby.Okuzukey.Api
{
    /// <summary>Request DTO for the settings page, see <see cref="KomgaKeyStatusApi"/>.</summary>
    [Authenticated(Roles = "Admin")]
    [Route("/Okuzukey/KomgaKeyStatus", "GET", Summary = "Tells whether a Komga API key is saved")]
    public class GetKomgaKeyStatus : IReturn<KomgaKeyStatusResult>
    {
    }

    /// <summary>Whether a Komga API key is saved; never the key itself.</summary>
    public class KomgaKeyStatusResult
    {
        public bool IsSaved { get; set; }

        /// <summary>A key is saved, but it cannot be decrypted and must be entered again.</summary>
        public bool IsUnreadable { get; set; }
    }

    /// <summary>The settings page never shows the saved API key, only this status.</summary>
    public class KomgaKeyStatusApi : IService
    {
        public object Get(GetKomgaKeyStatus request)
        {
            var config = Plugin.Instance.Configuration;
            return new KomgaKeyStatusResult
            {
                IsSaved = !string.IsNullOrWhiteSpace(config.KomgaApiKey),
                IsUnreadable = KomgaApiKey.IsUnreadable(config)
            };
        }
    }
}
