namespace BonakMarket.ERP.Services;

// Transient native identity snapshot, never persisted in the mapping table.
internal sealed record ErpLocalCustomerIdentity(int Id, string Mobile, string NationalCode, string FirstName, string LastName, bool ProfileIncomplete, string Email, string Company, int? GuildId);
