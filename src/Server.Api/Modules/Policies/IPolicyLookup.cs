using Microsoft.EntityFrameworkCore;
using Server.Data;

namespace Server.Api.Modules.Policies;

public sealed record PolicySummary(Guid Id, string Name);

public interface IPolicyLookup
{
    Task<IReadOnlyList<PolicySummary>> ListAsync(CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class PolicyLookup : IPolicyLookup
{
    private readonly BillingDbContext db;

    public PolicyLookup(BillingDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        this.db = db;
    }

    public async Task<IReadOnlyList<PolicySummary>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.Policies
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new PolicySummary(p.Id, p.Name))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Policies.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken);
}
