using System;
using System.Collections.Generic;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Never exposes a provider token outside the initial, owned browser handoff.</summary>
internal static class OnlinePaymentHandoffProjection
{
    internal static StorefrontPaymentDto Attach(StorefrontPaymentDto dto, OnlinePaymentStartResult result)
    {
        if (dto == null || result?.Outcome != OnlinePaymentStartOutcome.AwaitingPayment ||
            result.PaymentId != dto.PaymentId || result.Status != PaymentAttemptStatus.AwaitingPayment ||
            dto.Status != "awaiting_payment" || dto.IsOrderPaid || dto.RequiresReconciliation ||
            dto.OrderPaymentStatus?.Id != (int)PaymentStatus.Pending ||
            result.Handoff?.Url == null)
        {
            return dto;
        }

        var handoff = result.Handoff;
        var url = handoff.Url;
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort ||
            !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) ||
            !string.IsNullOrEmpty(url.Fragment))
        {
            throw new InvalidOperationException("Invalid gateway handoff.");
        }

        if (dto.Provider == BehpardakhtProvider.SystemName)
        {
            if (!BehpardakhtClient.IsSafeRefId(handoff.FormRefId) ||
                url.AbsoluteUri != BehpardakhtSaleResult.PaymentFormAction.AbsoluteUri)
            {
                throw new InvalidOperationException("Invalid Behpardakht form handoff.");
            }

            return dto with
            {
                RedirectUrl = null,
                Handoff = new StorefrontPaymentHandoffDto("POST", url.AbsoluteUri,
                    new Dictionary<string, string> { ["RefId"] = handoff.FormRefId })
            };
        }

        string prefix = dto.Provider switch
        {
            PardakhtNovinProvider.SystemName => "https://pna.shaparak.ir/mhui/home/index/",
            ZarinpalProvider.SystemName => "https://www.zarinpal.com/pg/StartPay/",
            _ => throw new InvalidOperationException("Unsupported payment handoff.")
        };
        if (handoff.FormRefId != null || !url.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid gateway redirect.");
        }

        var token = Uri.UnescapeDataString(url.AbsoluteUri[prefix.Length..]);
        bool valid = dto.Provider == PardakhtNovinProvider.SystemName
            ? PardakhtNovinClient.IsSafeToken(token) : ZarinpalClient.IsSafeAuthority(token);
        if (!valid)
        {
            throw new InvalidOperationException("Invalid gateway redirect token.");
        }

        return dto with
        {
            RedirectUrl = url.AbsoluteUri,
            Handoff = new StorefrontPaymentHandoffDto("GET", url.AbsoluteUri)
        };
    }
}
