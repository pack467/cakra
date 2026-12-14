using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Server.Data.Interceptors;

namespace Server.Data.DesignTime;

public sealed class SqliteBillingDbContextFactory : IDesignTimeDbContextFactory<SqliteBillingDbContext>
{
    public SqliteBillingDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<SqliteBillingDbContext>();
        optionsBuilder
            .UseSqlite(DatabaseOptions.DefaultSqliteConnectionString)
            .AddInterceptors(new SqlitePragmaConnectionInterceptor());

        return new SqliteBillingDbContext(optionsBuilder.Options);
    }
}
