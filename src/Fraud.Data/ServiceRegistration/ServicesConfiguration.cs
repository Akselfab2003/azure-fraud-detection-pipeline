using Fraud.Data.Context;
using Fraud.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fraud.Data.ServiceRegistration
{
    public static class ServicesConfiguration
    {
        // Aspire integration: gives pooling, health check, OpenTelemetry tracing/metrics and retries.
        // The Azure variant signs in with Entra when the connection string has no password,
        // and uses the password as before when it does (local Aspire).
        // "FraudDB" must match the database resource name in the AppHost.
        public static IHostApplicationBuilder ConfigureDatabaseServices(this IHostApplicationBuilder builder)
        {
            builder.AddAzureNpgsqlDbContext<FraudDbContext>("FraudDB",
                configureDbContextOptions: options => options.UseNpgsql(npgsql => npgsql.UseVector()));

            builder.Services.AddScoped<ITransactionRepository, TransactionRepository>()
                            .AddScoped<ICaseRepository, CaseRepository>()
                            .AddScoped<IUnitOfWork, UnitOfWork>()
                            .AddScoped<IGroundTruthRepository, GroundTruthRepository>();

            return builder;
        }

        // Runs in Development, or when Database:MigrateOnStartup is set (the Azure dev
        // environment, see infra/modules/apps.bicep). EF takes a database lock while migrating, so
        // two services calling this at startup is safe.
        public static async Task MigrateDatabaseAsync(this IHost host, CancellationToken ct = default)
        {
            var migrateOnStartup = host.Services.GetRequiredService<IConfiguration>().GetValue<bool>("Database:MigrateOnStartup");
            if (!migrateOnStartup && !host.Services.GetRequiredService<IHostEnvironment>().IsDevelopment())
                return;

            await using var scope = host.Services.CreateAsyncScope();
            var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Fraud.Data.Migrations");
            var db = scope.ServiceProvider.GetRequiredService<FraudDbContext>();

            await db.Database.MigrateAsync(ct);
            logger.LogInformation("Database migration completed successfully.");
        }
    }
}
