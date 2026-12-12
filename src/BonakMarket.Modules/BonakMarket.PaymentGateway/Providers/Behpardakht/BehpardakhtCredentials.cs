namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Write-only merchant credential bundle protected as one versioned value.</summary>
internal sealed class BehpardakhtCredentials
{
    public BehpardakhtCredentials()
    {
    }

    public long TerminalId { get; set; }
    public string UserName { get; set; }
    public string Password { get; set; }
    public bool StandardSaleAmountConfirmed { get; set; }
    public bool RefundContractConfirmed { get; set; }
}
