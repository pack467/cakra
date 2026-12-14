using Microsoft.EntityFrameworkCore;
using Server.Data;

namespace Server.Api.Modules.Pricing;

public sealed record PricingProfileSummary(Guid Id, string Name);

public interface IPricingProfileLookup
{
    Task<IReadOnlyList<PricingProfileSummary>> ListAsync(CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class PricingProfileLookup : IPricingProfileLookup
{
    private readonly BillingDbContext db;

    public PricingProfileLookup(BillingDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        this.db = db;
    }

    public async Task<IReadOnlyList<PricingProfileSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.PricingProfiles
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new PricingProfileSummary(p.Id, p.Name))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.PricingProfiles.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken);
}
