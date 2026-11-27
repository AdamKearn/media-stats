using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace MediaStats.Jellyfin
{
    public sealed class ServiceRegistrator : IPluginServiceRegistrator
    {
        public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        {
            serviceCollection.AddSingleton<EngineHost>();
            serviceCollection.AddHostedService(sp => sp.GetRequiredService<EngineHost>());
        }
    }
}
