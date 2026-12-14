using Microsoft.EntityFrameworkCore;
using Server.Data.Converters;

namespace Server.Data;

public sealed class PostgresBillingDbContext : BillingDbContext
{
    public PostgresBillingDbContext(DbContextOptions<PostgresBillingDbContext> options)
        : base(options)
    {
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }
}
