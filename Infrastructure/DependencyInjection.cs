using Application.Activities;
using Infrastructure.Activities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Infrastructure;

public static class DependencyInjection
{
    private const string ConnectionStringVariable = "POSTGRES_ACTIVITIES_DB_CONNECTION_STRING";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                $"The {ConnectionStringVariable} environment variable is not set.");

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IActivityRepository, ActivitiesPostgresDataProvider>();

        return services;
    }
}
