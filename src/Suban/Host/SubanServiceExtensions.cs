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

    /// <summary>
    /// 注册全局块级局部视图覆写映射（可单独调用，也可与 <see cref="AddSuban"/> 配合，支持多次调用累加）。
    /// </summary>
    public static IServiceCollection AddSubanBlockViews(
        this IServiceCollection services,
        Action<BlockViewOverrides> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(BlockViewOverrides))?.ImplementationInstance as BlockViewOverrides;
        var overrides = existing ?? new BlockViewOverrides();
        configure(overrides);
        if (existing is null)
            services.AddSingleton(overrides);
        return services;
    }

    public static WebApplication MapSubanAssets(this WebApplication app)
    {
        app.MapAssets();
        return app;
    }
}
