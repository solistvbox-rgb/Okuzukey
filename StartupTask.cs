using Emby.Okuzukey.Helpers;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Logging;

namespace Emby.Okuzukey
{
    /// <summary>
    /// Runs once at every server start. Not done in the constructor of <see cref="Plugin"/>, because
    /// Emby cannot save a plugin configuration yet at that point.
    /// </summary>
    public class StartupTask : IServerEntryPoint
    {
        private readonly ILogger _logger;

        public StartupTask(ILogger logger)
        {
            _logger = FilteredLogger.Wrap(logger);
        }

        public void Run()
        {
            KomgaApiKey.ProtectSavedKey(Plugin.Instance, _logger);
        }

        public void Dispose()
        {
        }
    }
}
