using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Suban;

/// <summary>宿主站点接入素版（Suban）的一键服务与端点注册扩展。</summary>
public static class SubanServiceExtensions
{
    public static IServiceCollection AddSuban(
        this IServiceCollection services,
        Action<AssetBundlerOptions>? configureAssets = null)
    {
        var options = new AssetBundlerOptions();
        configureAssets?.Invoke(options);
        services.TryAddSingleton(options);
        services.TryAddSingleton<AssetBundler>();
        services.TryAddSingleton<IBlockExtensionRenderer>(NullBlockExtensionRenderer.Instance);
        return services;
    }

    public static WebApplication MapSubanAssets(this WebApplication app)
    {
        app.MapAssets();
        return app;
    }
}
