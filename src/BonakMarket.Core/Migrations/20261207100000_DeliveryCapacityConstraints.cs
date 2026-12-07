using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-07 10:00:00", "Core: Delivery capacity invariants")]
internal sealed class DeliveryCapacityConstraints : Migration
{
    public override void Up()
    {
        // Scheduling is currently enabled only on SQL Server. Validate existing
        // rows rather than repair silently.
        IfDatabase("SqlServer").Execute.Sql("""
            IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DeliverySlot_Capacity' AND parent_object_id = OBJECT_ID(N'DeliverySlot'))
                ALTER TABLE DeliverySlot WITH CHECK ADD CONSTRAINT CK_DeliverySlot_Capacity
                    CHECK (Capacity > 0 AND AllocatedCount >= 0 AND AllocatedCount <= Capacity);
            IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DeliverySlot_Window' AND parent_object_id = OBJECT_ID(N'DeliverySlot'))
                ALTER TABLE DeliverySlot WITH CHECK ADD CONSTRAINT CK_DeliverySlot_Window CHECK (EndUtc > StartUtc);
            IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DeliveryReservation_State' AND parent_object_id = OBJECT_ID(N'DeliveryReservation'))
                ALTER TABLE DeliveryReservation WITH CHECK ADD CONSTRAINT CK_DeliveryReservation_State
                    CHECK (Version > 0 AND ((Status = 1 AND OrderId IS NULL AND ExpiresAtUtc IS NOT NULL)
                        OR (Status = 2 AND OrderId IS NOT NULL AND ExpiresAtUtc IS NULL)
                        OR (Status = 3 AND ExpiresAtUtc IS NULL)
                        OR (Status = 4 AND OrderId IS NULL AND ExpiresAtUtc IS NULL)));
            """);
    }

    public override void Down()
    {
        // Preserve the constraints that protect existing allocations.
    }
}
