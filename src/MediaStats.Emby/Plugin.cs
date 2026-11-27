using System;
using System.Collections.Generic;
using System.IO;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using MediaStats.Core.Model;

namespace MediaStats.Emby
{
    public class PluginConfiguration : BasePluginConfiguration
    {
        public MediaStatsSettings Settings { get; set; } = new MediaStatsSettings();
    }

    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasThumbImage
    {
        public static readonly Guid PluginId = new Guid("871099f9-3c49-4644-ba0d-a385d8614e89");

        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
            : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
            // Stable across plugin upgrades (versioned plugin folders are replaced on update).
            DataDirectory = System.IO.Path.Combine(applicationPaths.PluginConfigurationsPath, "MediaStats", "data");
        }

        /// <summary>Default directory for the MediaStats database.</summary>
        public string DataDirectory { get; }

        public static Plugin Instance { get; private set; }

        public override string Name => "MediaStats";

        public override Guid Id => PluginId;

        public override string Description => "Playback, user and library analytics dashboard for Emby.";

        /// <summary>Plugin image shown in Emby's plugin list (embedded in this DLL).</summary>
        public ImageFormat ThumbImageFormat => ImageFormat.Png;

        public Stream GetThumbImage() => GetType().Assembly.GetManifestResourceStream("MediaStats.Emby.thumb.png");

        public IEnumerable<PluginPageInfo> GetPages()
        {
            var ns = GetType().Namespace;
            return new[]
            {
                new PluginPageInfo
                {
                    Name = "MediaStats",
                    DisplayName = "MediaStats",
                    EmbeddedResourcePath = ns + ".Pages.host.html",
                    EnableInMainMenu = true,
                    MenuSection = "server",
                    MenuIcon = "insights",
                    IsMainConfigPage = true,
                },
                new PluginPageInfo
                {
                    Name = "mediastatshostjs",
                    EmbeddedResourcePath = ns + ".Pages.host.js",
                },

                // Dashboard code and styles, loaded by the page above into the server UI.
                new PluginPageInfo { Name = "mediastatsjs", EmbeddedResourcePath = "MediaStats.Web/app.js" },
                new PluginPageInfo { Name = "mediastatschartsjs", EmbeddedResourcePath = "MediaStats.Web/charts.js" },
                new PluginPageInfo { Name = "mediastatscss", EmbeddedResourcePath = "MediaStats.Web/app.css" },
            };
        }
    }
}
