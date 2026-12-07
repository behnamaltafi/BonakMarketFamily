namespace BonakMarket.ERP.Authentication;

/// <summary>Credentials stored using the existing ERP secret protection service.</summary>
public sealed class ErpUsernamePassword
{
    public string Username { get; set; }
    public string Password { get; set; }
}
