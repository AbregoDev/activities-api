using Application.Activities;
using Infrastructure.Activities;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, string? activitiesFilePath = null)
    {
        services.AddSingleton<IActivityRepository>(_ => new ActivitiesFileDataProvider(activitiesFilePath));

        return services;
    }
}
