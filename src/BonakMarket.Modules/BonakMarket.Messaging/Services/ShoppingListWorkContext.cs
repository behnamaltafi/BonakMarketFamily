using BonakMarket.Core;
using BonakMarket.Core.Checkout.Tax;
using BonakMarket.Core.Common;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;

namespace BonakMarket.Messaging.Services;

// A fixed evaluation identity. Unlike the native HTTP context, no setter persists
// language, currency, tax display, or customer impersonation state.
internal sealed class ShoppingListWorkContext : IWorkContext
{
    private Customer _customer;
    private Language _language;
    private Currency _currency;
    private TaxDisplayType? _tax;
    private int _storeId;

    internal void SetIdentity(Customer customer, int storeId)
    {
        if (_customer != null || customer == null || customer.Id <= 0 || storeId <= 0)
            throw new InvalidOperationException("Invalid evaluation identity.");
        _customer = customer;
        _storeId = storeId;
    }

    internal void SetCurrencyAndLanguage(Currency currency, Language language)
    {
        if (_currency != null || currency == null || language == null)
            throw new InvalidOperationException("Invalid evaluation currency or language.");
        _currency = currency;
        _language = language;
    }

    internal void SetTax(TaxDisplayType tax)
    {
        if (_tax.HasValue)
            throw new InvalidOperationException("Evaluation tax basis is already fixed.");
        _tax = tax;
    }

    public bool IsInitialized => _customer != null && _currency != null && _language != null && _tax.HasValue;

    public Task InitializeAsync() => IsInitialized ? Task.CompletedTask :
        throw new InvalidOperationException("Evaluation context must be initialized explicitly.");

    public Customer CurrentCustomer
    {
        get => _customer ?? throw Uninitialized();
        set => throw ReadOnly();
    }

    public Customer CurrentImpersonator => null;

    public Language WorkingLanguage
    {
        get => _language ?? throw Uninitialized();
        set => throw ReadOnly();
    }

    public Currency WorkingCurrency
    {
        get => _currency ?? throw Uninitialized();
        set => throw ReadOnly();
    }

    public TaxDisplayType TaxDisplayType
    {
        get => _tax ?? throw Uninitialized();
        set => throw ReadOnly();
    }

    public bool IsAdminArea
    {
        get => false;
        set => throw ReadOnly();
    }

    public Task<TaxDisplayType> GetTaxDisplayTypeAsync(Customer customer, int storeId)
    {
        if (customer?.Id != CurrentCustomer.Id || storeId != _storeId)
            throw new InvalidOperationException("Evaluation cannot resolve another customer or store.");
        return Task.FromResult(TaxDisplayType);
    }

    private static InvalidOperationException Uninitialized() => new("Evaluation context is not initialized.");
    private static InvalidOperationException ReadOnly() => new("Evaluation context is read-only.");
}
