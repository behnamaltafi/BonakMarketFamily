using FluentMigrator;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-07 10:10:00", "Core: Delivery query indexes")]
internal sealed class DeliveryQueryIndexes : Migration
{
    public override void Up()
    {
        EnsureIndex(nameof(DeliveryReservation), "IX_DeliveryReservation_DeliverySlotId", nameof(DeliveryReservation.DeliverySlotId));
        EnsureIndex(nameof(DeliveryReservation), "IX_DeliveryReservation_OrderId", nameof(DeliveryReservation.OrderId));
        EnsureIndex(nameof(Order), "IX_Order_ScheduledDeliveryStartUtc", nameof(Order.ScheduledDeliveryStartUtc));
    }

    private void EnsureIndex(string table, string index, string column)
    {
        if (!Schema.Table(table).Index(index).Exists())
        {
            Create.Index(index).OnTable(table).OnColumn(column).Ascending();
        }
    }

    public override void Down()
    {
        // Keep indexes on persisted scheduling data.
    }
}
