using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;

namespace Emby.Okuzukey.Api
{
    /// <summary>Request DTO for the settings page loader, see <see cref="BuildApi"/>.</summary>
    [Authenticated(Roles = "Admin")]
    [Route("/Okuzukey/Build", "GET", Summary = "Identifies the installed build of the plugin")]
    public class GetBuild : IReturn<BuildResult>
    {
    }

    /// <summary>The installed build.</summary>
    public class BuildResult
    {
        /// <summary>Different for every build whose code or pages differ, even with the same version number.</summary>
        public string Id { get; set; }
    }

    /// <summary>Tells loader.js which build is installed, so the browser never shows the settings page of an older one.</summary>
    public class BuildApi : IService
    {
        public object Get(GetBuild request)
        {
            return new BuildResult { Id = typeof(BuildApi).Assembly.ManifestModule.ModuleVersionId.ToString("N") };
        }
    }
}
