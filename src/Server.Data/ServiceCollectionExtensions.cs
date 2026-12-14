using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Server.Data.Interceptors;

namespace Server.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBillingData(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(DatabaseOptions.SectionName);
        var provider = section[nameof(DatabaseOptions.Provider)] ?? DatabaseOptions.SqliteProvider;
        var connectionString = section[nameof(DatabaseOptions.ConnectionString)]
            ?? configuration.GetConnectionString("Billing")
            ?? configuration.GetConnectionString("Default");

        return services.AddBillingData(options =>
        {
            options.Provider = provider;
            options.ConnectionString = connectionString;
        });
    }

    public static IServiceCollection AddBillingData(
        this IServiceCollection services,
        Action<DatabaseOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new DatabaseOptions();
        configure(options);

        var provider = options.Provider?.Trim() ?? DatabaseOptions.SqliteProvider;
        if (string.Equals(provider, DatabaseOptions.SqliteProvider, StringComparison.OrdinalIgnoreCase))
        {
            var connectionString = string.IsNullOrWhiteSpace(options.ConnectionString)
                ? DatabaseOptions.DefaultSqliteConnectionString
                : options.ConnectionString;

            services.AddSingleton<SqlitePragmaConnectionInterceptor>();
            services.AddDbContext<SqliteBillingDbContext>((sp, builder) =>
            {
                var interceptor = sp.GetRequiredService<SqlitePragmaConnectionInterceptor>();
                builder.UseSqlite(connectionString).AddInterceptors(interceptor);
            });
            services.AddScoped<BillingDbContext>(sp => sp.GetRequiredService<SqliteBillingDbContext>());
            return services;
        }

        if (string.Equals(provider, DatabaseOptions.PostgresProvider, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                throw new InvalidOperationException(
                    "Database:ConnectionString is required when Database:Provider is PostgreSQL.");
            }

            services.AddDbContext<PostgresBillingDbContext>(builder => builder.UseNpgsql(options.ConnectionString));
            services.AddScoped<BillingDbContext>(sp => sp.GetRequiredService<PostgresBillingDbContext>());
            return services;
        }

        throw new InvalidOperationException(
            $"Unsupported Database:Provider '{options.Provider}'. Supported values: 'Sqlite', 'PostgreSQL'.");
    }
}
