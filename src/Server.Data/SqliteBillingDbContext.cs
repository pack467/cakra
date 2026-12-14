using Microsoft.EntityFrameworkCore;
using Server.Data.Converters;

namespace Server.Data;

public sealed class SqliteBillingDbContext : BillingDbContext
{
    public SqliteBillingDbContext(DbContextOptions<SqliteBillingDbContext> options)
        : base(options)
    {
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetToStringConverter>();
    }
}
