using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Composes admin configuration cards and delegates merchant writes to native credential stores.</summary>
public sealed class PaymentGatewayAdminService(PardakhtNovinConfigurationService pna,
    ZarinpalConfigurationService zarinpal, BehpardakhtConfigurationService behpardakht,
    IPaymentService payments, IPermissionService permissions)
{
    private const string ResourcePrefix = "Plugins.PaymentGateway.";

    internal Task<MerchantConfigurationStatus> SaveCredentialAsync(string provider, int storeId,
        Guid expectedConfigurationId, string credential, CancellationToken ct)
    {
        var credentialStore = provider switch
        {
            PaymentGatewayCatalog.PardakhtNovin => pna.CredentialStore,
            PaymentGatewayCatalog.Zarinpal => zarinpal.CredentialStore,
            PaymentGatewayCatalog.Behpardakht => behpardakht.CredentialStore,
            _ => throw new ArgumentException("Unsupported payment provider.", nameof(provider))
        };
        return credentialStore.SaveAsync(storeId, expectedConfigurationId, credential, ct);
    }

    internal async Task<PaymentGatewayAdminModel> BuildModelAsync(string provider, Store store, CancellationToken ct)
    {
        var model = new PaymentGatewayAdminModel
        {
            SelectedProvider = provider,
            StoreId = store?.Id ?? 0,
            StoreName = store?.Name,
            CanReconcile = await permissions.AuthorizeAsync(Permissions.Order.Read)
        };
        bool canEdit = await permissions.AuthorizeAsync(Permissions.Configuration.PaymentMethod.Update);

        model.Providers =
        [
            await BuildCardAsync(PaymentGatewayCatalog.PardakhtNovin, PardakhtNovinProvider.SystemName, "NewCorporationPin",
                pna.CredentialStore, model.StoreId, canEdit, ct),
            await BuildCardAsync(PaymentGatewayCatalog.Zarinpal, ZarinpalProvider.SystemName, "NewMerchantId",
                zarinpal.CredentialStore, model.StoreId, canEdit, ct),
            await BuildCardAsync(PaymentGatewayCatalog.Behpardakht, BehpardakhtProvider.SystemName, "MerchantPassword",
                behpardakht.CredentialStore, model.StoreId, canEdit, ct)
        ];
        return model;
    }

    private async Task<GatewayConfigurationCardModel> BuildCardAsync(string key, string systemName,
        string credentialResource, MerchantCredentialStore credentialStore, int storeId, bool canEdit, CancellationToken ct)
    {
        var card = new GatewayConfigurationCardModel
        {
            ProviderKey = key,
            ProviderNameResourceKey = PaymentGatewayCatalog.ResourceKey(key),
            CredentialResourceKey = ResourcePrefix + "Fields." + credentialResource,
            StatusResourceKey = ResourcePrefix + "Configuration.SelectStore"
        };

        if (storeId <= 0)
        {
            return card;
        }

        card.NativeEnabled = await payments.IsPaymentProviderEnabledAsync(systemName, storeId);
        try
        {
            var state = await credentialStore.ReadAsync(storeId, ct);
            card.ExpectedConfigurationId = state.ConfigurationId;
            card.HasCredential = credentialStore.IsConfigured(state, storeId);
            if (await credentialStore.HasPaymentHistoryAsync(storeId, ct))
            {
                card.StatusResourceKey = ResourcePrefix + "Configuration.PaymentHistoryExists";
            }
            else if (await credentialStore.HasOtherStoreConfigurationAsync(storeId, ct))
            {
                card.StatusResourceKey = ResourcePrefix + "Configuration.OtherStoreConfigured";
            }
            else
            {
                card.CanSave = canEdit;
                card.StatusResourceKey = ResourcePrefix + "Configuration." +
                    (card.HasCredential ? "CredentialStored" : "CredentialMissing");
            }
        }
        catch (InvalidOperationException)
        {
            card.StatusResourceKey = ResourcePrefix + "Configuration.InvalidConfiguration";
        }

        return card;
    }
}
