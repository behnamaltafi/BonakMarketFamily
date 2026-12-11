using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

/// <summary>Varanegar customer capability, independent of local identity and checkout.</summary>
public sealed class VaranegarCustomerProvider(VaranegarODataClient odata, ErpHttpClient http, ErpEndpointPolicy endpoints) : IErpCustomerProvider
{
    private static readonly JsonSerializerOptions WriteJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly JsonSerializerOptions ResponseJson = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public string SystemName => "Varanegar";

    public async Task<ErpPage<ErpCustomer>> GetCustomersAsync(ErpConnection c, int skip, int take, CancellationToken ct)
        => new(await ReadAsync(c, skip, take, null, ct));

    public async Task<IReadOnlyList<ErpCustomer>> FindCustomerByMobileAsync(ErpConnection c, string mobile, CancellationToken ct)
    {
        var value = VaranegarCustomerLookup.Mobile(mobile);
        var rows = await ReadAsync(c, 0, 2, VaranegarCustomerLookup.MobileFilter(value), ct);
        if (rows.Any(x => !VaranegarCustomerLookup.MatchesMobile(x.Mobile, value)))
            throw new ErpIntegrationException("customer_filter_mismatch");
        return rows;
    }

    public async Task<IReadOnlyList<ErpCustomer>> FindCustomerByNationalCodeAsync(ErpConnection c, string nationalCode, CancellationToken ct)
    {
        var value = VaranegarCustomerLookup.NationalCode(nationalCode);
        var rows = await ReadAsync(c, 0, 2, "NationalCode eq '" + value + "'", ct);
        if (rows.Any(x => !VaranegarCustomerLookup.MatchesNationalCode(x.NationalCode, value)))
            throw new ErpIntegrationException("customer_filter_mismatch");
        return rows;
    }

    public async Task<IReadOnlyList<ErpCustomer>> FindCustomerByIdAsync(ErpConnection c, string externalId, CancellationToken ct)
    {
        var id = VaranegarCustomerLookup.CustomerId(externalId).ToString(CultureInfo.InvariantCulture);
        var rows = await ReadAsync(c, 0, 2, "CustId eq " + id, ct);
        if (rows.Any(x => x.ExternalId != id))
            throw new ErpIntegrationException("customer_filter_mismatch");
        return rows;
    }

    /// <inheritdoc />
    public void ValidateCustomerCreation(ErpConnection c, ErpCustomerWriteRequest customer)
    {
        WriteSettings(c);
        var item = BuildItem(customer, null);
        RequireCreationIdentity(item);
    }

    public async Task<ErpCustomerWriteResult> CreateCustomerAsync(ErpConnection c, ErpCustomerWriteRequest customer, CancellationToken ct)
    {
        var settings = WriteSettings(c);
        var item = BuildItem(customer, null);
        // Best effort duplicate check in the selected branch, not an idempotency guarantee.
        RequireCreationIdentity(item);
        if ((item.Mobile != null && (await FindCustomerByMobileAsync(c, item.Mobile, ct)).Count != 0) ||
            (item.NationalCode != null && (await FindCustomerByNationalCodeAsync(c, item.NationalCode, ct)).Count != 0))
            throw new ErpIntegrationException("erp_customer_already_exists");
        return await WriteAsync(c, settings, item, 1, ct);
    }

    public async Task<ErpCustomerWriteResult> UpdateCustomerAsync(ErpConnection c, string externalId, ErpCustomerWriteRequest customer, CancellationToken ct)
    {
        var settings = WriteSettings(c);
        var id = VaranegarCustomerLookup.CustomerId(externalId);
        var item = BuildItem(customer, id);
        var existing = await FindCustomerByIdAsync(c, externalId, ct);
        if (existing.Count != 1)
            throw new ErpIntegrationException(existing.Count == 0 ? "erp_customer_not_found" : "erp_customer_ambiguous");
        if ((item.Mobile != null && (await FindCustomerByMobileAsync(c, item.Mobile, ct)).Any(x => x.ExternalId != existing[0].ExternalId)) ||
            (item.NationalCode != null && (await FindCustomerByNationalCodeAsync(c, item.NationalCode, ct)).Any(x => x.ExternalId != existing[0].ExternalId)))
            throw new ErpIntegrationException("erp_customer_identity_conflict");
        return await WriteAsync(c, settings, item, 2, ct);
    }

    private async Task<ErpCustomer[]> ReadAsync(ErpConnection c, int skip, int take, string filter, CancellationToken ct)
    {
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        var rows = await odata.ReadAsync<VaranegarCustomerRow>(c, settings.CustomersPath, skip, take, "CustId", filter, ct);
        return rows.Select(Map).ToArray();
    }

    private static ErpCustomer Map(VaranegarCustomerRow row)
    {
        if (row.CustId is not > 0 || string.IsNullOrWhiteSpace(row.CustCode))
            throw new ErpIntegrationException("invalid_customer_row");
        return new ErpCustomer
        {
            ExternalId = row.CustId.Value.ToString(CultureInfo.InvariantCulture),
            Code = row.CustCode, OldCode = row.OldCode, FirstName = row.FirstName, LastName = row.LastName,
            Name = row.CustName, StoreName = row.StoreName, DistributionId = Id(row.DCRef), DistributionCode = row.DCCode,
            DistributionName = row.DCName, TypeName = row.CustTypeName, RegistrationTypeName = row.CustRegTypeName,
            CategoryId = Id(row.CustCtgrRef), CategoryName = row.CustCtgrName, ActivityId = Id(row.CustActRef),
            ActivityName = row.CustActName, LevelId = Id(row.CustLevelRef), LevelName = row.CustLevelName,
            CityId = Id(row.CityRef), CityName = row.CityName, RegionName = row.RegionName, AreaName = row.AreaName,
            Address = row.Address, Phone = row.Phone, Mobile = row.Mobile, Email = row.Email, PostalCode = row.PostCode,
            NationalCode = row.NationalCode, RegistrationNumber = row.CustRegisterNo, EconomicCode = row.EconCode,
            CategoryCode = row.CustCtgrCode, ActivityCode = row.CustActCode, LevelCode = row.CustLevelCode,
            CityCode = row.CityCode, SalePathId = Id(row.SalePathRef), SalePathNumber = row.SalePathNo,
            SalePathName = row.SalePathName, DealerCode = row.DealerCode, DealerName = row.DealerName,
            DistributionPathId = Id(row.DistPathRef), DistributionPathNumber = row.DistPathNo, DistributionPathName = row.DistPathName,
            Comment = row.Comment, ParentCustomerId = Id(row.ParentCustomerId), IsParent = ParseBit(row.IsParent),
            ParentType = row.ParentType, ParentTypeTitle = row.ParentTypeTitle,
            CustomerGroupId = Id(row.CustomerGroupId), CustomerGroupName = row.CustomerGroupName,
            Status = row.CustStatus, DebtCredit = row.BedCredit, DocumentCredit = row.AsnCredit,
            SourceModifiedDate = row.ModifiedDate, SourceChangeTimestamp = row.ChangeTimeStamp
        };
    }

    private static bool? ParseBit(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number is 0 or 1)
            return number == 1;
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            if (bool.TryParse(text, out var bit)) return bit;
            if (text is "0" or "1") return text == "1";
        }
        throw new ErpIntegrationException("invalid_customer_row");
    }

    private static string Id(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static void RequireCreationIdentity(VaranegarCustomerWriteItem item)
    {
        if (item.Mobile == null && item.NationalCode == null)
            throw new ErpIntegrationException("customer_identity_required");
    }

    private static VaranegarSettings WriteSettings(ErpConnection c)
    {
        if (!c.Enabled) throw new ErpIntegrationException("connection_disabled");
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        if (!settings.EnableCustomerWrites) throw new ErpIntegrationException("erp_customer_writes_disabled");
        return settings;
    }

    private async Task<ErpCustomerWriteResult> WriteAsync(ErpConnection c, VaranegarSettings settings, VaranegarCustomerWriteItem item, int action, CancellationToken ct)
    {
        var path = endpoints.Relative(endpoints.ValidateBase(c.BaseUrl), settings.CustomerWritePath);
        var uri = new UriBuilder(path) { Query = "ActionType=" + action.ToString(CultureInfo.InvariantCulture) }.Uri;
        // The document describes a body List<CustItems>. Confirm the actual deployed binding before enabling writes.
        var body = JsonSerializer.Serialize(new[] { item }, WriteJson);
        using var document = await http.PostOnceAsync(c, uri, body, ct);
        try
        {
            var root = document.RootElement;
            var rows = root.ValueKind switch
            {
                JsonValueKind.Array => root.Deserialize<VaranegarCustomerWriteResponse[]>(ResponseJson),
                JsonValueKind.Object => new[] { root.Deserialize<VaranegarCustomerWriteResponse>(ResponseJson) },
                _ => null
            };
            if (rows == null || rows.Length == 0 || rows.Any(x => x == null || x.MessageType is not (0 or 1 or -1)))
                throw new ErpIntegrationException("customer_write_outcome_unknown");

            var messages = rows.Select(x => new ErpCustomerWriteMessage(x.MessageType.Value, x.PropertyName, x.ResultMessage)).ToArray();
            var identities = rows.Where(x => x.MessageType == 0 && !string.IsNullOrWhiteSpace(x.ExtraInfo1))
                .Select(x => (Id: ResultId(x.ExtraInfo2), Code: x.ExtraInfo1))
                .Where(x => x.Id != null).Distinct().ToArray();
            // A partial or contradictory identity in an otherwise informational response is not a confirmed write.
            var incompleteIdentity = rows.Any(x => HasIdentity(x) &&
                (string.IsNullOrWhiteSpace(x.ExtraInfo1) || ResultId(x.ExtraInfo2) == null));
            if (!incompleteIdentity && rows.All(x => x.MessageType == 0) && identities.Length == 1 &&
                (!item.CustId.HasValue || identities[0].Id == item.CustId.Value.ToString(CultureInfo.InvariantCulture)))
                return new ErpCustomerWriteResult(ErpCustomerWriteStatus.Succeeded, identities[0].Id, identities[0].Code, messages);
            if (rows.All(x => x.MessageType == 1) && rows.All(x => !HasIdentity(x)))
                return new ErpCustomerWriteResult(ErpCustomerWriteStatus.Rejected, null, null, messages);
            return new ErpCustomerWriteResult(ErpCustomerWriteStatus.RequiresReview, null, null, messages);
        }
        catch (JsonException)
        {
            throw new ErpIntegrationException("customer_write_outcome_unknown");
        }
    }

    private static bool HasIdentity(VaranegarCustomerWriteResponse row)
        => !string.IsNullOrWhiteSpace(row.ExtraInfo1) ||
            row.ExtraInfo2.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) &&
            (row.ExtraInfo2.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(row.ExtraInfo2.GetString()));

    private static string ResultId(JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id.ToString(CultureInfo.InvariantCulture) : null;
    }

    private static VaranegarCustomerWriteItem BuildItem(ErpCustomerWriteRequest input, int? id)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new VaranegarCustomerWriteItem
        {
            CustId = id,
            ReferenceCode = Text(input.ReferenceCode, 100, true),
            FirstName = Text(input.FirstName, 400, true),
            LastName = Text(input.LastName, 400, true),
            StoreName = Text(input.StoreName, 800, true),
            CustTypeName = Text(input.TypeName, 200, true),
            CustRegTypeName = Text(input.RegistrationTypeName, 200, true),
            CustCtgrName = Text(input.CategoryName, 200, true),
            CustActName = Text(input.ActivityName, 200, true),
            CustLevelName = Text(input.LevelName, 200, true),
            CityName = Text(input.CityName, 100, true),
            Address = Text(input.Address, 400),
            Phone = Text(input.Phone, 50),
            Mobile = string.IsNullOrWhiteSpace(input.Mobile) ? null : VaranegarCustomerLookup.Mobile(input.Mobile),
            CustRegisterNo = Text(input.RegistrationNumber, 50),
            Email = Text(input.Email, 50),
            PostCode = Text(input.PostalCode, 50),
            EconCode = Text(input.EconomicCode, 50),
            NationalCode = string.IsNullOrWhiteSpace(input.NationalCode) ? null : VaranegarCustomerLookup.NationalCode(input.NationalCode),
            Comment = Text(input.Comment, 200),
            RoleCode = Text(input.RoleCode, 50),
            Latitude = Coordinate(input.Latitude, 90),
            Longitude = Coordinate(input.Longitude, 99)
        };
    }

    private static string Text(string value, int maxLength, bool required = false)
    {
        value = value?.Trim();
        if ((required && string.IsNullOrWhiteSpace(value)) || (value != null && (value.Length > maxLength || value.Any(char.IsControl))))
            throw new ErpIntegrationException("invalid_customer_write_field");
        return value;
    }

    private static string Coordinate(decimal? value, int max)
    {
        if (value.HasValue && (Math.Abs(value.Value) > max || decimal.Round(value.Value, 8) != value.Value))
            throw new ErpIntegrationException("invalid_customer_coordinate");
        return value?.ToString("0.########", CultureInfo.InvariantCulture);
    }
}
