using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

internal static class PaymentRefundPolicy
{
    internal static bool MatchesPaidOrder(PaymentAttempt attempt, Order order)
        => attempt != null && order != null && !order.Deleted &&
            attempt.ProviderSystemName == BehpardakhtProvider.SystemName &&
            attempt.HoldsOrderReservation && attempt.ApplicationStatus == PaymentApplicationStatus.Applied &&
            OnlinePaymentSettlementPolicy.HasVerifiedEvidence(attempt) &&
            attempt.OriginalOrderGuid == order.OrderGuid && attempt.OriginalCustomerId == order.CustomerId &&
            attempt.OrderId == order.Id && attempt.StoreId == order.StoreId &&
            order.PaymentMethodSystemName == attempt.ProviderSystemName &&
            order.AuthorizationTransactionId == attempt.Authority && order.CaptureTransactionId == attempt.ReferenceId &&
            order.PaidDateUtc.HasValue && order.OrderTotal == attempt.Amount &&
            order.PaymentStatus is PaymentStatus.Paid or PaymentStatus.PartiallyRefunded;

    internal static bool CanReserve(PaymentAttempt attempt, Order order, long appliedRefunds, long amount)
        => MatchesPaidOrder(attempt, order) && appliedRefunds >= 0 &&
            order.RefundedAmount == appliedRefunds && appliedRefunds <= attempt.Amount &&
            order.PaymentStatus == (appliedRefunds == 0 ? PaymentStatus.Paid : PaymentStatus.PartiallyRefunded) &&
            amount > 0 && amount <= attempt.Amount - appliedRefunds;
}
