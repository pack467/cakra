using System.Reflection;
using FluentAssertions;
using Server.Core.Common;
using Server.Core.Members;
using Server.Core.Pos;
using Server.Core.Pricing;
using Server.Core.Sessions;
using Server.Core.Shifts;

namespace Server.Core.Tests;

public class DomainEntityTests
{
    [Fact]
    public void DomainEntitiesHaveNoEntityFrameworkAttributes()
    {
        var assembly = typeof(Wallet).Assembly;

        foreach (var type in assembly.GetTypes())
        {
            type.GetCustomAttributes(inherit: false)
                .Select(a => a.GetType().Namespace)
                .Should().NotContain(ns => ns != null && ns.StartsWith("System.ComponentModel.DataAnnotations", StringComparison.Ordinal));

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                property.GetCustomAttributes(inherit: false)
                    .Select(a => a.GetType().Namespace)
                    .Should().NotContain(ns => ns != null && ns.StartsWith("System.ComponentModel.DataAnnotations", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void NoEntityExposesAMutableBalanceProperty()
    {
        var assembly = typeof(Wallet).Assembly;

        var balanceProperties = assembly.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(p => p.Name.Contains("Balance", StringComparison.OrdinalIgnoreCase))
            .ToList();

        balanceProperties.Should().BeEmpty("saldo harus dihitung dari SUM(ledger_entries.amount), bukan kolom mutable.");
    }

    [Fact]
    public void VersionedEntitiesImplementIVersionedEntity()
    {
        typeof(Session).Should().Implement<IVersionedEntity>();
        typeof(Product).Should().Implement<IVersionedEntity>();
        typeof(Shift).Should().Implement<IVersionedEntity>();
    }

    [Fact]
    public void PricingRuleEntryUsesLongIdMatchingPricingEngine()
    {
        typeof(PricingRuleEntry).GetProperty(nameof(PricingRuleEntry.Id))!.PropertyType
            .Should().Be<long>();
    }
}
