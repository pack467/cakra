using System.Diagnostics.CodeAnalysis;
using Shared;

namespace Server.Pricing;

public interface IPricingEngine
{
    /// <summary>Estimates the charge for a half-open interval using the supplied pricing profile.</summary>
    /// <remarks>
    /// Time bands use the profile's local time and lines report UTC. The matching rule with the highest
    /// priority wins, with the lowest ID breaking ties. The engine rounds the total time outside a package
    /// to the billing unit before applying hourly rates. Up rounds toward the next unit and Nearest rounds
    /// to the closest unit, with ties rounded up. The engine prices the rounded duration using the rates for
    /// the corresponding time bands, which can reach beyond the requested end. It accumulates the hourly
    /// charges using integer arithmetic and rounds their sum up to whole rupiah.
    /// A package is eligible according to its activation time, covers time through its duration or exclusive
    /// expiration, and contributes one flat price if the session overlaps it. A prepaid package contributes
    /// zero. Member and then coupon discounts apply to the charge, with the amount payable after each
    /// percentage discount rounded down. Coupon eligibility is evaluated at the session start. The minimum
    /// charge applies last when there is billable duration outside any active package. A zero-duration session
    /// or a session fully covered by a prepaid package costs zero.
    /// </remarks>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
        Justification = "The pricing contract specifies the parameter name end.")]
    Quote Estimate(PricingContext ctx, DateTimeOffset start, DateTimeOffset end);

    /// <summary>Finds the longest duration affordable from the supplied start time.</summary>
    /// <remarks>
    /// When all effective hourly rates across the week evaluate to zero and any fixed or minimum charges are
    /// covered, the engine immediately returns unlimited time up to the largest representable UTC timestamp.
    /// Otherwise, the binary search is bounded by a 30-day horizon.
    /// </remarks>
    RemainingTime RemainingFor(PricingContext ctx, Money balance, DateTimeOffset now);
}
