using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Imaging.BackgroundRemoval;

public static class BackgroundRemovalServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IBackgroundRemovalService"/> (one per app, so the model is loaded once and photos are cut one at a time).
    /// Settings come from the <c>BackgroundRemoval</c> configuration section, then <paramref name="configure"/>, which must set the model folder.
    /// </summary>
    /// <example><code>services.AddBackgroundRemoval(o => o.ModelFolder = Path.Combine(dataRoot, "models"));</code></example>
    public static IServiceCollection AddBackgroundRemoval(this IServiceCollection services, Action<BackgroundRemovalOptions> configure)
    {
        services.AddOptions<BackgroundRemovalOptions>()
            .BindConfiguration(BackgroundRemovalOptions.Section)
            .Configure(configure)
            .Validate(o => !o.Enabled || !string.IsNullOrWhiteSpace(o.ModelFolder), "BackgroundRemoval needs a ModelFolder.");
        services.AddHttpClient(nameof(BackgroundRemovalService));
        services.AddSingleton<IBackgroundRemovalService, BackgroundRemovalService>();
        return services;
    }
}
