using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Maps a verified source snapshot to non-persistent profile suggestions.</summary>
internal static class ErpCustomerProfileProjector
{
    internal static async Task<ErpCustomerProfilePreview> ProjectAsync(SmartDbContext db, ErpCustomerMapping mapping,
        ErpLocalCustomerIdentity local, ErpCustomer source, CancellationToken ct)
    {
        var email = PlaceholderToNull(local.Email);
        var sourceEmail = PlaceholderToNull(source.Email);
        var fields = new List<ErpProfileField>
        {
            Compare("FirstName", local.FirstName, source.FirstName, 225),
            Compare("LastName", local.LastName, source.LastName, 225),
            Compare("Email", email, sourceEmail, 500, x => new EmailAddressAttribute().IsValid(x), StringComparison.OrdinalIgnoreCase),
            Compare("Company", local.Company, source.StoreName, 255),
            // Both identity keys are matched before projection. Do not copy or expose either value.
            new("Mobile", null, null, ErpProfileFieldStatus.Unchanged),
            new("NationalCode", null, null, ErpProfileFieldStatus.Unchanged)
        };

        // ERP activity and native guild are different namespaces. A unique active title is a review candidate only.
        var activity = Clean(source.ActivityName);
        var currentGuild = local.GuildId.HasValue
            ? await db.Guilds.AsNoTracking().Where(x => x.Id == local.GuildId.Value).Select(x => x.Title).SingleOrDefaultAsync(ct)
            : null;
        int? suggestedGuildId = null;
        var guildStatus = ErpProfileFieldStatus.NoSourceValue;
        if (activity != null)
        {
            if (activity.Length > 225 || activity.Any(char.IsControl))
            {
                guildStatus = ErpProfileFieldStatus.Invalid;
                activity = null;
            }
            else
            {
                var candidates = await db.Guilds.AsNoTracking().Where(x => x.IsActive && x.Title == activity)
                    .OrderBy(x => x.Id).Select(x => new { x.Id, x.Title }).Take(2).ToListAsync(ct);
                if (candidates.Count == 1 && string.Equals(candidates[0].Title, activity, StringComparison.Ordinal))
                {
                    if (local.GuildId == candidates[0].Id)
                        guildStatus = ErpProfileFieldStatus.Unchanged;
                    else
                    {
                        suggestedGuildId = candidates[0].Id;
                        guildStatus = local.GuildId.HasValue ? ErpProfileFieldStatus.Conflict : ErpProfileFieldStatus.RequiresReview;
                    }
                }
                else
                    guildStatus = ErpProfileFieldStatus.RequiresReview;
            }
        }
        fields.Add(new("Guild", currentGuild, activity, guildStatus));

        // Addresses are separate native entities. Never treat ERP region/branch IDs as local geography IDs.
        fields.Add(Review("City", source.CityName, 100));
        fields.Add(Review("Address", source.Address, 400));
        fields.Add(Review("PostalCode", source.PostalCode, 50));

        return new ErpCustomerProfilePreview(local.Id, mapping.CompanyCode, mapping.SourceCode,
            source.ExternalId, mapping.Revision, DateTime.UtcNow, local.ProfileIncomplete, suggestedGuildId, fields.ToArray());
    }

    private static ErpProfileField Compare(string field, string current, string source, int maxLength,
        Func<string, bool> validate = null, StringComparison comparison = StringComparison.Ordinal)
    {
        current = Clean(current);
        source = Clean(source);
        if (source == null)
            return new(field, current, null, ErpProfileFieldStatus.NoSourceValue);
        if (source.Length > maxLength || source.Any(char.IsControl) || (validate != null && !validate(source)))
            return new(field, current, null, ErpProfileFieldStatus.Invalid);
        var status = current == null ? ErpProfileFieldStatus.Suggested :
            string.Equals(current, source, comparison) ? ErpProfileFieldStatus.Unchanged : ErpProfileFieldStatus.Conflict;
        return new(field, current, source, status);
    }

    private static ErpProfileField Review(string field, string value, int maxLength)
    {
        value = Clean(value);
        if (value == null) return new(field, null, null, ErpProfileFieldStatus.NoSourceValue);
        if (value.Length > maxLength || value.Any(char.IsControl)) return new(field, null, null, ErpProfileFieldStatus.Invalid);
        return new(field, null, value, ErpProfileFieldStatus.RequiresReview);
    }

    private static string Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string PlaceholderToNull(string value)
        => value?.Trim().EndsWith("@accounts.invalid", StringComparison.OrdinalIgnoreCase) == true ? null : Clean(value);
}
