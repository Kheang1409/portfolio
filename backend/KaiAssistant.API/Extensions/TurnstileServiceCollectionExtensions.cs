using KaiAssistant.Application.Interfaces;
using KaiAssistant.Application.Options;
using KaiAssistant.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KaiAssistant.API.Extensions;

public static class TurnstileServiceCollectionExtensions
{
    public static IServiceCollection AddTurnstileVerification(
        this IServiceCollection services,
        Action<TurnstileOptions>? configureOptions = null)
    {
        if (services == null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        services.AddOptions<TurnstileOptions>()
            .BindConfiguration(TurnstileOptions.SectionName);

        if (configureOptions is not null)
        {
            services.Configure(configureOptions);
        }

        services.AddHttpClient<ITurnstileVerificationService, TurnstileVerificationService>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<TurnstileOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });

        return services;
    }
}
