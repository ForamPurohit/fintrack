using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Messaging;
using FinTrack.Infrastructure.Tax;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddFinTrackInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        services.AddDbContext<FinTrackDbContext>(o => o.UseNpgsql(
            config.GetConnectionString("Default"),
            npg => npg.EnableRetryOnFailure(3)));

        services.AddSingleton<ITaxCalculator, CanadianTaxCalculator>();
        services.AddSingleton<RabbitMqConnection>();
        return services;
    }
}
