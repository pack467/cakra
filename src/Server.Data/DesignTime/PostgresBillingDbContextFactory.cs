using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Server.Data.DesignTime;

public sealed class PostgresBillingDbContextFactory : IDesignTimeDbContextFactory<PostgresBillingDbContext>
{
    public PostgresBillingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("BILLING_POSTGRES_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=billing_design;Username=postgres;Password=postgres";

        var optionsBuilder = new DbContextOptionsBuilder<PostgresBillingDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new PostgresBillingDbContext(optionsBuilder.Options);
    }
}
