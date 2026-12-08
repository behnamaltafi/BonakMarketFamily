using System.Globalization;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.Messaging.Contracts;
using BonakMarket.PaymentGateway.Contracts;

namespace BonakMarket.ERP.Services;

/// <summary>Consumes the existing durable payment fact. Only local transactional work is allowed here.</summary>
public sealed class ErpPaymentAppliedHandler(SmartDbContext db, ErpPaymentAutomation automation,
    ErpOperationRouter router, ErpNativeOrderQueue queue, ErpSalesWriteJournal journal, ErpReceiptAutomation receipts) : IMessageHandler<PaymentAppliedMessage>
{
    public const string ConsumerName = "erp.payment-applied";

    public async Task HandleAsync(PaymentAppliedMessage message, MessageEnvelope envelope, CancellationToken ct)
    {
        if (!ValidEnvelope(message, envelope))
            throw new PermanentMessageException();
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("ERP payment handling requires the local inbox transaction.");

        var policy = automation.Settings(message.StoreId);
        // Deliberate opt-out: not a historical backfill and no work queued while disabled.
        if (!policy.Enabled)
            return;
        var payment = await automation.ReadVerifiedAsync(message, policy, ct);
        var route = await router.ResolveAsync(policy.CompanyCode, "Orders", ct);
        var evidence = await queue.PreparePaymentAsync(route, policy.SourceCode, message.OrderId, message.StoreId, payment, ct);
        await journal.ReserveInTransactionAsync(route.Connection, evidence, "Queued", true, ct);
        await receipts.StageAsync(policy, evidence, route.Connection, ct);
    }

    internal static bool ValidEnvelope(PaymentAppliedMessage message, MessageEnvelope envelope)
        => message != null && envelope != null && message.PaymentId != Guid.Empty && message.OrderGuid != Guid.Empty &&
            message.OrderId > 0 && message.StoreId > 0 && message.Amount > 0 && message.CurrencyCode == "IRR" &&
            envelope.MessageType == PaymentAppliedMessage.MessageType && envelope.MessageVersion == PaymentAppliedMessage.Version &&
            envelope.Source == "BonakMarket.PaymentGateway" && envelope.MessageId == message.PaymentId &&
            envelope.CorrelationId == message.PaymentId && envelope.StoreId == message.StoreId &&
            envelope.PartitionKey == "order:" + message.OrderId.ToString(CultureInfo.InvariantCulture);
}
