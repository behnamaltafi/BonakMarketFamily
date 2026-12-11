using System;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;
using BonakMarket.Messaging.Contracts;
using BonakMarket.PaymentGateway.Contracts;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpPaymentAppliedHandlerTests
{
    [Test]
    public void Envelope_is_bound_to_existing_payment_contract()
    {
        var payment = new PaymentAppliedMessage(Guid.NewGuid(), 42, Guid.NewGuid(), 1, 150000, "IRR");
        var envelope = new MessageEnvelope
        {
            MessageId = payment.PaymentId, CorrelationId = payment.PaymentId, StoreId = 1,
            MessageType = PaymentAppliedMessage.MessageType, MessageVersion = PaymentAppliedMessage.Version,
            Source = "BonakMarket.PaymentGateway", PartitionKey = "order:42", Payload = "{}"
        };
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment, envelope), Is.True);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment, envelope with { StoreId = 2 }), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment, envelope with { Source = "other" }), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment, envelope with { MessageId = Guid.NewGuid() }), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { CurrencyCode = "IRT" }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { PaymentId = Guid.Empty }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { OrderGuid = Guid.Empty }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { OrderId = 0 }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { StoreId = 0 }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { Amount = 0 }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment with { Amount = -1 }, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(null, envelope), Is.False);
        Assert.That(ErpPaymentAppliedHandler.ValidEnvelope(payment, null), Is.False);
    }

    [Test]
    public void Activation_requires_verified_units_and_exact_route()
    {
        var policy = new ErpPaymentAutomationSettings();
        Assert.Throws<ErpIntegrationException>(() => ErpPaymentAutomation.ValidatePolicy(policy));
        policy.Enabled = true;
        policy.SaleUnitsAndDefaultsVerified = true;
        policy.ApprovedFromUtc = DateTimeOffset.UtcNow;
        policy.CompanyCode = "company";
        policy.SourceCode = "source";
        policy.BusinessTimeZone = "Asia/Tehran";
        Assert.DoesNotThrow(() => ErpPaymentAutomation.ValidatePolicy(policy));
        var fingerprint = ErpPaymentAutomation.Fingerprint(policy);
        policy.SourceCode = "other";
        Assert.That(ErpPaymentAutomation.Fingerprint(policy), Is.Not.EqualTo(fingerprint));
        policy.EnableReceipt = true;
        Assert.Throws<ErpIntegrationException>(() => ErpPaymentAutomation.ValidatePolicy(policy));
    }
    [Test]
    public void Automatic_receipt_requires_explicit_finance_approval_of_capture_accounting()
    {
        var policy = new ErpPaymentAutomationSettings
        {
            Enabled = true, SaleUnitsAndDefaultsVerified = true, ApprovedFromUtc = DateTimeOffset.UtcNow,
            CompanyCode = "company", SourceCode = "source", BusinessTimeZone = "UTC",
            EnableReceipt = true, MerchantAccountId = Guid.NewGuid(), BankAccountId = 1, ReceiptCurrencyCode = "IRR"
        };
        Assert.Throws<ErpIntegrationException>(() => ErpPaymentAutomation.ValidatePolicy(policy));
        policy.GatewayCaptureAccountingApproved = true;
        Assert.DoesNotThrow(() => ErpPaymentAutomation.ValidatePolicy(policy));
    }

}
