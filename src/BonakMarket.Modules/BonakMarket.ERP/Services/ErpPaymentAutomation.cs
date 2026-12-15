using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.PaymentGateway.Contracts;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Reads the committed native payment and the explicit trusted store policy, without remote calls.</summary>
public sealed class ErpPaymentAutomation(SmartDbContext db, IConfiguration configuration, ICurrencyService currencies)
{
    internal ErpPaymentAutomationSettings Settings(int storeId)
        => configuration.GetSection("BonakMarket:ERP:PaymentAutomation:Stores:" + storeId.ToString(CultureInfo.InvariantCulture))
            .Get<ErpPaymentAutomationSettings>() ?? new();

    internal static void ValidatePolicy(ErpPaymentAutomationSettings policy)
    {
        if (!policy.Enabled || !policy.SaleUnitsAndDefaultsVerified || !policy.ApprovedFromUtc.HasValue ||
            string.IsNullOrWhiteSpace(policy.CompanyCode) || policy.CompanyCode.Length > 80 ||
            string.IsNullOrWhiteSpace(policy.SourceCode) || policy.SourceCode.Length > 80 ||
            string.IsNullOrWhiteSpace(policy.BusinessTimeZone))
            throw new ErpIntegrationException("erp_payment_policy_unverified");
        if (policy.EnableReceipt && (!policy.GatewayCaptureAccountingApproved || policy.MerchantAccountId == null || policy.MerchantAccountId == Guid.Empty ||
            policy.BankAccountId is not > 0 || policy.ReceiptCurrencyCode is not ("IRR" or "IRT")))
            throw new ErpIntegrationException("erp_receipt_policy_unverified");
    }

    internal static bool HasValidIdentity(PaymentAppliedMessage message)
        => message.PaymentId != Guid.Empty && message.OrderGuid != Guid.Empty &&
            message.OrderId > 0 && message.StoreId > 0 && message.Amount > 0 && message.CurrencyCode == "IRR";

    internal static string Fingerprint(ErpPaymentAutomationSettings policy)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(policy)));

    internal async Task<ErpAppliedPaymentEvidence> ReadVerifiedAsync(PaymentAppliedMessage message, ErpPaymentAutomationSettings policy, CancellationToken ct)
    {
        ValidatePolicy(policy);
        if (!HasValidIdentity(message) ||
            currencies.PrimaryCurrency.CurrencyCode != "IRR")
            throw new ErpIntegrationException("erp_payment_identity_mismatch");

        var attempt = await db.Set<PaymentAttempt>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.PublicId == message.PaymentId, ct);
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.OrderId && x.StoreId == message.StoreId, ct);
        if (attempt == null || order == null || order.Deleted || order.OrderStatus == OrderStatus.Cancelled ||
            order.PaymentStatus != PaymentStatus.Paid || order.RefundedAmount != 0 || !order.PaidDateUtc.HasValue ||
            order.OrderGuid != message.OrderGuid || order.OrderTotal != message.Amount ||
            attempt.OrderId != order.Id || attempt.StoreId != order.StoreId || attempt.OriginalOrderGuid != order.OrderGuid ||
            attempt.OriginalCustomerId != order.CustomerId || attempt.Amount != message.Amount || attempt.CurrencyCode != "IRR" ||
            attempt.Status != PaymentAttemptStatus.Succeeded || attempt.ApplicationStatus != PaymentApplicationStatus.Applied ||
            !attempt.HoldsOrderReservation || !attempt.VerifiedOnUtc.HasValue ||
            string.IsNullOrWhiteSpace(attempt.Authority) || string.IsNullOrWhiteSpace(attempt.ReferenceId) ||
            order.PaymentMethodSystemName != attempt.ProviderSystemName ||
            order.AuthorizationTransactionId != attempt.Authority || order.CaptureTransactionId != attempt.ReferenceId)
            throw new ErpIntegrationException("erp_payment_identity_mismatch");

        // A newly paid older order is not automatically enrolled under newly approved sale-unit assumptions.
        if (DateTime.SpecifyKind(order.CreatedOnUtc, DateTimeKind.Utc) < policy.ApprovedFromUtc.Value.UtcDateTime ||
            DateTime.SpecifyKind(order.PaidDateUtc.Value, DateTimeKind.Utc) < policy.ApprovedFromUtc.Value.UtcDateTime)
            throw new ErpIntegrationException("erp_payment_before_activation");
        if (policy.EnableReceipt && policy.MerchantAccountId != attempt.MerchantAccountId)
            throw new ErpIntegrationException("erp_receipt_merchant_mismatch");

        DateOnly date;
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(policy.BusinessTimeZone);
            date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(order.PaidDateUtc.Value, DateTimeKind.Utc), zone));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            throw new ErpIntegrationException("erp_payment_business_timezone_invalid");
        }
        return new(message.PaymentId, message.OrderGuid, attempt.MerchantAccountId, message.Amount, date, Fingerprint(policy));
    }

    internal async Task<ErpPaymentAutomationSettings> RevalidateAsync(ErpSalesWriteEvidence evidence, CancellationToken ct)
    {
        var payment = evidence.Payment;
        if (payment == null || evidence.StoreId is not > 0 || evidence.LocalOrderId is not > 0)
            throw new ErpIntegrationException("erp_payment_identity_mismatch");
        var policy = Settings(evidence.StoreId.Value);
        ValidatePolicy(policy);
        if (policy.CompanyCode != evidence.CompanyCode || policy.SourceCode != evidence.SourceCode ||
            Fingerprint(policy) != payment.PolicyFingerprint)
            throw new ErpIntegrationException("erp_payment_policy_changed");
        var current = await ReadVerifiedAsync(new PaymentAppliedMessage(payment.PaymentId, evidence.LocalOrderId.Value,
            payment.OrderGuid, evidence.StoreId.Value, payment.AmountRial, "IRR"), policy, ct);
        if (current != payment)
            throw new ErpIntegrationException("erp_payment_identity_mismatch");
        return policy;
    }
}
