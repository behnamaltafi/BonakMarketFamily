using BonakMarket.Core.Checkout.Payment;
using System.Data;
using Microsoft.EntityFrameworkCore.Storage;
using BonakMarket.Core.Common;
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Checkout.Orders;

public partial class OrderProcessingService : IOrderProcessingService
{
    public virtual async Task MarkAsAuthorizedAsync(Order order)
    {
        Guard.NotNull(order);
        await using var lifecycle = await AcquireCurrentOrderAsync(order);
        if (OrderLifecycleLock.IsSupported(_db) && order.OrderStatus == OrderStatus.Cancelled)
        {
            throw new PaymentException(T("Order.LifecycleConflict"));
        }

        order.PaymentStatusId = (int)PaymentStatus.Authorized;

        AddOrderNotes(order, T("Admin.OrderNotice.OrderMarkedAsAuthorized"));

        // INFO: CheckOrderStatus performs commit.
        await CheckOrderStatusAsync(order);
    }

    public virtual async Task MarkOrderAsPaidAsync(Order order)
    {
        Guard.NotNull(order);
        await using var lifecycle = await AcquireCurrentOrderAsync(order);

        if (!order.CanMarkOrderAsPaid())
        {
            throw new PaymentException(T("Order.CannotMarkPaid"));
        }

        order.PaymentStatusId = (int)PaymentStatus.Paid;
        order.PaidDateUtc = DateTime.UtcNow;

        AddOrderNotes(order, T("Admin.OrderNotice.OrderMarkedAsPaid"));

        // INFO: CheckOrderStatus performs commit.
        await CheckOrderStatusAsync(order);

        if (order.PaymentStatus == PaymentStatus.Paid)
        {
            await _eventPublisher.PublishOrderPaidAsync(order);
        }
    }

    public virtual async Task<bool> CanCaptureAsync(Order order)
    {
        Guard.NotNull(order);

        if (order.OrderStatus == OrderStatus.Cancelled || order.OrderStatus == OrderStatus.Pending)
            return false;

        if (order.PaymentStatus == PaymentStatus.Authorized && await _paymentService.SupportCaptureAsync(order.PaymentMethodSystemName))
            return true;

        return false;
    }

    public virtual async Task CaptureAsync(Order order)
    {
        Guard.NotNull(order);
        await using var lifecycle = await AcquireCurrentOrderAsync(order);

        if (!await CanCaptureAsync(order))
        {
            throw new PaymentException(T("Order.CannotCapture"));
        }

        try
        {
            var result = await _paymentService.CaptureAsync(new()
            {
                Order = order
            });

            order.CaptureTransactionId = result.CaptureTransactionId;
            order.CaptureTransactionResult = result.CaptureTransactionResult.Truncate(400);
            order.PaymentStatus = result.NewPaymentStatus;
            order.PaidDateUtc = result.NewPaymentStatus == PaymentStatus.Paid ? DateTime.UtcNow : order.PaidDateUtc;

            AddOrderNotes(order, T("Admin.OrderNotice.OrderCaptured"));

            // INFO: CheckOrderStatus performs commit.
            await CheckOrderStatusAsync(order);

            if (order.PaymentStatus == PaymentStatus.Paid)
            {
                await _eventPublisher.PublishOrderPaidAsync(order);
            }
        }
        catch (Exception ex)
        {
            AddOrderNotes(order, T("Admin.OrderNotice.OrderCaptureError", order.GetOrderNumber()).ToString() + " " + ex.Message);
            await _db.SaveChangesAsync();
            ex.ReThrow();
        }
    }

    public virtual async Task<bool> CanRefundAsync(Order order)
    {
        Guard.NotNull(order);

        if (ManagedOnlinePaymentMethods.Contains(order.PaymentMethodSystemName) || !await CanUseNativeRefundAsync(order))
            return false;

        if (order.OrderTotal == decimal.Zero)
            return false;

        // Only partial refunds allowed if already refunded.
        if (order.RefundedAmount > decimal.Zero)
            return false;

        // Uncomment the lines below in order to allow this operation for cancelled orders.
        //if (order.OrderStatus == OrderStatus.Cancelled)
        //    return false;

        if (order.PaymentStatus == PaymentStatus.Paid && await _paymentService.SupportRefundAsync(order.PaymentMethodSystemName))
            return true;

        return false;
    }

    public virtual async Task RefundAsync(Order order)
    {
        Guard.NotNull(order);

        if (!await CanRefundAsync(order))
        {
            throw new PaymentException(T("Order.CannotRefund"));
        }

        try
        {
            var request = new RefundPaymentRequest
            {
                Order = order,
                AmountToRefund = new Money(order.OrderTotal, _primaryCurrency),
                IsPartialRefund = false
            };

            var result = await _paymentService.RefundAsync(request);
            var totalAmountRefunded = order.RefundedAmount + order.OrderTotal;

            order.RefundedAmount = totalAmountRefunded;
            order.PaymentStatus = result.NewPaymentStatus;

            AddOrderNotes(order, T("Admin.OrderNotice.OrderRefunded", request.AmountToRefund.ToString(true)));

            // INFO: CheckOrderStatus performs commit.
            await CheckOrderStatusAsync(order);
        }
        catch (Exception ex)
        {
            AddOrderNotes(order, T("Admin.OrderNotice.OrderRefundError", order.GetOrderNumber()).ToString() + " " + ex.Message);
            await _db.SaveChangesAsync();
            ex.ReThrow();
        }
    }

    public virtual async Task RefundOfflineAsync(Order order)
    {
        Guard.NotNull(order);

        await RunNativeOfflineRefundAsync(order, order.OrderTotal, full: true);
    }

    public virtual async Task<bool> CanPartiallyRefundAsync(Order order, decimal amountToRefund)
    {
        Guard.NotNull(order);

        if (ManagedOnlinePaymentMethods.Contains(order.PaymentMethodSystemName) || !await CanUseNativeRefundAsync(order))
            return false;

        if (order.OrderTotal == decimal.Zero)
            return false;

        // Uncomment the lines below in order to allow this operation for cancelled orders.
        //if (order.OrderStatus == OrderStatus.Cancelled)
        //    return false;

        var canBeRefunded = order.OrderTotal - order.RefundedAmount;
        if (canBeRefunded <= decimal.Zero)
            return false;

        if (amountToRefund > canBeRefunded)
            return false;

        if ((order.PaymentStatus == PaymentStatus.Paid || order.PaymentStatus == PaymentStatus.PartiallyRefunded) &&
            await _paymentService.SupportPartiallyRefundAsync(order.PaymentMethodSystemName))
            return true;

        return false;
    }

    public virtual async Task PartiallyRefundAsync(Order order, decimal amountToRefund)
    {
        Guard.NotNull(order);

        if (!await CanPartiallyRefundAsync(order, amountToRefund))
        {
            throw new PaymentException(T("Order.CannotPartialRefund"));
        }

        try
        {
            var request = new RefundPaymentRequest
            {
                Order = order,
                AmountToRefund = new Money(amountToRefund, _primaryCurrency),
                IsPartialRefund = true
            };

            var result = await _paymentService.RefundAsync(request);

            var totalAmountRefunded = order.RefundedAmount + amountToRefund;
            order.RefundedAmount = totalAmountRefunded;
            order.PaymentStatus = result.NewPaymentStatus;

            AddOrderNotes(order, T("Admin.OrderNotice.OrderPartiallyRefunded", request.AmountToRefund.ToString(true)));

            // INFO: CheckOrderStatus performs commit.
            await CheckOrderStatusAsync(order);
        }
        catch (Exception ex)
        {
            AddOrderNotes(order, T("Admin.OrderNotice.OrderPartiallyRefundError", order.GetOrderNumber()).ToString() + " " + ex.Message);
            await _db.SaveChangesAsync();
            ex.ReThrow();
        }
    }

    public virtual async Task PartiallyRefundOfflineAsync(Order order, decimal amountToRefund)
    {
        Guard.NotNull(order);

        await RunNativeOfflineRefundAsync(order, amountToRefund, full: false);
    }

    /// <inheritdoc/>
    public virtual async Task<bool> CanUseNativeRefundAsync(Order order)
    {
        Guard.NotNull(order);

        // Existing online orders must fail closed even if the payment module is uninstalled.
        if (ManagedOnlinePaymentMethods.Contains(order.PaymentMethodSystemName) && !_refundGuards.Any())
        {
            return false;
        }

        foreach (var guard in _refundGuards)
        {
            if (await guard.BlocksNativeRefundAsync(order.Id))
            {
                return false;
            }
        }

        return true;
    }

    private async Task RunNativeOfflineRefundAsync(Order order, decimal amount, bool full)
    {
        if (!ManagedOnlinePaymentMethods.Contains(order.PaymentMethodSystemName))
        {
            if (!await CanUseNativeRefundAsync(order))
            {
                throw new PaymentException(T("Order.CannotRefund"));
            }

            await ApplyNativeOfflineRefundAsync(order, amount, full, finalizeBalance: false);
            return;
        }

        // The module's refund-intent creation and this native write must serialize.
        // Never accept a stale tracked order or join an unknown outer transaction.
        if (_db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            _db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            _db.Entry(order).State != EfState.Unchanged || _db.ChangeTracker.HasChanges())
        {
            throw new PaymentException(T("Order.CannotRefund"));
        }

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var persisted = await _db.Set<Order>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == order.Id);
        if (!MatchesRefundState(order, persisted) || !await CanUseNativeRefundAsync(order))
        {
            throw new PaymentException(T("Order.CannotRefund"));
        }

        try
        {
            await ApplyNativeOfflineRefundAsync(order, amount, full, finalizeBalance: false);
            await tx.CommitAsync();
        }
        catch
        {
            // Prevent the caller from accidentally saving a rolled-back financial change.
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <inheritdoc/>
    public virtual async Task ApplyConfirmedExternalRefundAsync(Order order, decimal amount, decimal expectedRefundedBefore)
    {
        Guard.NotNull(order);

        var transaction = _db.Database.CurrentTransaction;
        if (!ManagedOnlinePaymentMethods.Contains(order.PaymentMethodSystemName) ||
            _db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            transaction == null || transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable ||
            System.Transactions.Transaction.Current != null || _db.Entry(order).State != EfState.Unchanged ||
            expectedRefundedBefore < 0 || order.RefundedAmount != expectedRefundedBefore || amount <= 0 ||
            amount > order.OrderTotal - expectedRefundedBefore)
        {
            throw new PaymentException(T("Order.CannotRefund"));
        }

        var persisted = await _db.Set<Order>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == order.Id);
        if (!MatchesRefundState(order, persisted))
        {
            throw new PaymentException(T("Order.CannotRefund"));
        }

        await ApplyNativeOfflineRefundAsync(order, amount,
            full: expectedRefundedBefore == 0 && amount == order.OrderTotal, finalizeBalance: true);
    }

    private async Task ApplyNativeOfflineRefundAsync(Order order, decimal amount, bool full, bool finalizeBalance)
    {
        if (amount <= 0 || (full ? !order.CanRefundOffline() || amount != order.OrderTotal :
            !order.CanPartiallyRefundOffline(amount)))
        {
            throw new PaymentException(T(full ? "Order.CannotRefund" : "Order.CannotPartialRefund"));
        }

        order.RefundedAmount += amount;
        order.PaymentStatus = full || (finalizeBalance && order.RefundedAmount == order.OrderTotal)
            ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;

        var formattedAmount = new Money(amount, _primaryCurrency).ToString(true);
        AddOrderNotes(order, T(full ? "Admin.OrderNotice.OrderMarkedAsRefunded" :
            "Admin.OrderNotice.OrderMarkedAsPartiallyRefunded", formattedAmount));

        // INFO: CheckOrderStatus performs commit.
        await CheckOrderStatusAsync(order);
    }

    private static bool MatchesRefundState(Order order, Order persisted)
        => persisted != null && !persisted.Deleted && !order.Deleted &&
            persisted.OrderGuid == order.OrderGuid && persisted.CustomerId == order.CustomerId &&
            persisted.StoreId == order.StoreId && persisted.PaymentMethodSystemName == order.PaymentMethodSystemName &&
            persisted.OrderTotal == order.OrderTotal && persisted.RefundedAmount == order.RefundedAmount &&
            persisted.PaymentStatus == order.PaymentStatus && persisted.PaidDateUtc == order.PaidDateUtc &&
            persisted.OrderStatus == order.OrderStatus &&
            persisted.AuthorizationTransactionId == order.AuthorizationTransactionId &&
            persisted.CaptureTransactionId == order.CaptureTransactionId;

    public virtual async Task<bool> CanVoidAsync(Order order)
    {
        Guard.NotNull(order);

        if (order.OrderTotal == decimal.Zero)
            return false;

        // Uncomment the lines below in order to allow this operation for cancelled orders.
        //if (order.OrderStatus == OrderStatus.Cancelled)
        //    return false;

        if (order.PaymentStatus == PaymentStatus.Authorized && await _paymentService.SupportVoidAsync(order.PaymentMethodSystemName))
            return true;

        return false;
    }

    public virtual async Task VoidAsync(Order order)
    {
        Guard.NotNull(order);

        if (!await CanVoidAsync(order))
        {
            throw new PaymentException(T("Order.CannotVoid"));
        }

        try
        {
            var result = await _paymentService.VoidAsync(new()
            {
                Order = order
            });

            order.PaymentStatus = result.NewPaymentStatus;
            AddOrderNotes(order, T("Admin.OrderNotice.OrderVoided"));

            // INFO: CheckOrderStatus performs commit.
            await CheckOrderStatusAsync(order);
        }
        catch (Exception ex)
        {
            AddOrderNotes(order, T("Admin.OrderNotice.OrderVoidError", order.GetOrderNumber()).ToString() + " " + ex.Message);
            await _db.SaveChangesAsync();
            ex.ReThrow();
        }
    }

    public virtual async Task VoidOfflineAsync(Order order)
    {
        Guard.NotNull(order);

        if (!order.CanVoidOffline())
        {
            throw new PaymentException(T("Order.CannotVoid"));
        }

        order.PaymentStatusId = (int)PaymentStatus.Voided;
        AddOrderNotes(order, T("Admin.OrderNotice.OrderMarkedAsVoided"));

        // INFO: CheckOrderStatus performs commit.
        await CheckOrderStatusAsync(order);
    }

    public virtual async Task<bool> CanCancelRecurringPaymentAsync(RecurringPayment recurringPayment, Customer customerToValidate)
    {
        Guard.NotNull(recurringPayment);
        Guard.NotNull(customerToValidate);

        await _db.LoadReferenceAsync(recurringPayment, x => x.InitialOrder, false, q => q.Include(x => x.Customer));
        await _db.LoadCollectionAsync(customerToValidate, x => x.CustomerRoleMappings, false, q => q.Include(x => x.CustomerRole));

        var initialOrder = recurringPayment.InitialOrder;
        var customer = initialOrder?.Customer;

        if (customer == null || initialOrder == null || initialOrder.OrderStatus == OrderStatus.Cancelled)
        {
            return false;
        }

        if (customer.Id != customerToValidate.Id && !customerToValidate.IsAdmin())
        {
            return false;
        }

        var nextPaymentDate = await _paymentService.GetNextRecurringPaymentDateAsync(recurringPayment);
        return nextPaymentDate.HasValue;
    }

    public virtual async Task CancelRecurringPaymentAsync(RecurringPayment recurringPayment)
    {
        Guard.NotNull(recurringPayment);

        await _db.LoadReferenceAsync(recurringPayment, x => x.InitialOrder, false, q => q.Include(x => x.Customer));

        var initialOrder = recurringPayment.InitialOrder ?? throw new PaymentException(T("Order.InitialOrderDoesNotExistForRecurringPayment"));

        try
        {
            await _paymentService.CancelRecurringPaymentAsync(new()
            {
                Order = initialOrder
            });

            recurringPayment.IsActive = false;
            AddOrderNotes(initialOrder, T("Admin.OrderNotice.RecurringPaymentCancelled"));

            await _db.SaveChangesAsync();
            await _messageFactory.SendRecurringPaymentCancelledStoreOwnerNotificationAsync(recurringPayment, _localizationSettings.DefaultAdminLanguageId);
        }
        catch (Exception ex)
        {
            AddOrderNotes(initialOrder, T("Admin.OrderNotice.RecurringPaymentCancellationError", initialOrder.GetOrderNumber()).ToString() + " " + ex.Message);
            await _db.SaveChangesAsync();
            ex.ReThrow();
        }
    }

    public virtual async Task ProcessNextRecurringPaymentAsync(RecurringPayment recurringPayment)
    {
        Guard.NotNull(recurringPayment);

        if (!recurringPayment.IsActive)
        {
            throw new PaymentException(T("Payment.RecurringPaymentNotActive"));
        }

        await _db.LoadReferenceAsync(recurringPayment, x => x.InitialOrder, false, q => q.Include(x => x.Customer));

        var initialOrder = recurringPayment.InitialOrder ?? throw new PaymentException(T("Order.InitialOrderDoesNotExistForRecurringPayment"));
        var customer = initialOrder.Customer ?? throw new Exception(T("Customer.DoesNotExist"));
        var nextPaymentDate = await _paymentService.GetNextRecurringPaymentDateAsync(recurringPayment);

        if (!nextPaymentDate.HasValue)
        {
            throw new PaymentException(T("Payment.CannotCalculateNextPaymentDate"));
        }

        var paymentInfo = new ProcessPaymentRequest
        {
            StoreId = initialOrder.StoreId,
            CustomerId = customer.Id,
            OrderGuid = Guid.NewGuid(),
            IsRecurringPayment = true,
            InitialOrderId = initialOrder.Id,
            RecurringCycleLength = recurringPayment.CycleLength,
            RecurringCyclePeriod = recurringPayment.CyclePeriod,
            RecurringTotalCycles = recurringPayment.TotalCycles,
        };

        var result = await PlaceOrderAsync(paymentInfo);
        if (result.Success)
        {
            if (result.PlacedOrder == null)
            {
                throw new Exception(T("Order.NotFound", StringExtensions.NotAvailable));
            }

            recurringPayment.RecurringPaymentHistory.Add(new()
            {
                RecurringPayment = recurringPayment,
                CreatedOnUtc = DateTime.UtcNow,
                OrderId = result.PlacedOrder.Id
            });

            await _db.SaveChangesAsync();
        }
        else if (result.Errors.Count > 0)
        {
            throw new Exception(string.Join(" ", result.Errors));
        }
    }

    public virtual async Task<bool> IsDuplicatePaymentReferenceAsync(Exception ex)
    {
        if (ex is DbUpdateException dbEx && _db.DataProvider.IsUniquenessViolationException(dbEx))
        {
            var paymentReferenceHashCode = dbEx.Entries
                .Select(x => x.Entity)
                .OfType<Order>()
                .Select(x => x.PaymentReferenceHashCode)
                .FirstOrDefault(x => x.HasValue);

            return paymentReferenceHashCode.HasValue &&
                await _db.Orders
                    .IgnoreQueryFilters()
                    .AnyAsync(x => x.PaymentReferenceHashCode == paymentReferenceHashCode);
        }

        return false;
    }
}
