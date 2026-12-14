using Microsoft.EntityFrameworkCore;
using Server.Core.Devices;
using Server.Core.Members;
using Server.Core.Pricing;
using Server.Pricing;

namespace Server.Data.Seeding;

public static class BillingDataSeeder
{
    public const string DefaultMemberLevelName = "Reguler";
    public const string DefaultPricingProfileName = "Default";
    public const string DefaultDeviceGroupName = "Reguler";

    public static readonly Guid DefaultMemberLevelId = new("01900000-0000-7000-8000-000000000001");
    public static readonly Guid DefaultPricingProfileId = new("01900000-0000-7000-8000-000000000002");
    public static readonly Guid DefaultDeviceGroupId = new("01900000-0000-7000-8000-000000000003");

    private const string RegularHourlyRuleJson = """{"pcClass":"Regular","perHourRupiah":5000}""";
    private const string VipHourlyRuleJson = """{"pcClass":"VIP","perHourRupiah":8000}""";

    public static async Task SeedAsync(BillingDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        var hasChanges = false;

        var defaultLevelExists = await db.MemberLevels
            .AnyAsync(
                level => level.Id == DefaultMemberLevelId || level.Name == DefaultMemberLevelName,
                cancellationToken)
            .ConfigureAwait(false);

        if (!defaultLevelExists)
        {
            db.MemberLevels.Add(new MemberLevel
            {
                Id = DefaultMemberLevelId,
                Name = DefaultMemberLevelName,
                DiscountPercent = 0,
            });
            hasChanges = true;
        }

        var defaultProfile = await db.PricingProfiles
            .Include(profile => profile.Rules)
            .FirstOrDefaultAsync(
                profile => profile.Id == DefaultPricingProfileId || profile.Name == DefaultPricingProfileName,
                cancellationToken)
            .ConfigureAwait(false);

        if (defaultProfile is null)
        {
            defaultProfile = new PricingProfile
            {
                Id = DefaultPricingProfileId,
                Name = DefaultPricingProfileName,
            };
            db.PricingProfiles.Add(defaultProfile);
            hasChanges = true;
        }

        if (defaultProfile.Rules.Count == 0)
        {
            db.PricingRules.AddRange(
                new PricingRuleEntry
                {
                    ProfileId = defaultProfile.Id,
                    Kind = nameof(HourlyRate),
                    ParamsJson = RegularHourlyRuleJson,
                    Priority = 0,
                },
                new PricingRuleEntry
                {
                    ProfileId = defaultProfile.Id,
                    Kind = nameof(HourlyRate),
                    ParamsJson = VipHourlyRuleJson,
                    Priority = 0,
                });
            hasChanges = true;
        }

        var defaultGroupExists = await db.DeviceGroups
            .AnyAsync(
                group => group.Id == DefaultDeviceGroupId || group.Name == DefaultDeviceGroupName,
                cancellationToken)
            .ConfigureAwait(false);

        if (!defaultGroupExists)
        {
            db.DeviceGroups.Add(new DeviceGroup
            {
                Id = DefaultDeviceGroupId,
                Name = DefaultDeviceGroupName,
                PcClass = PcClass.Regular,
                PricingProfileId = defaultProfile.Id,
            });
            hasChanges = true;
        }

        if (hasChanges)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
