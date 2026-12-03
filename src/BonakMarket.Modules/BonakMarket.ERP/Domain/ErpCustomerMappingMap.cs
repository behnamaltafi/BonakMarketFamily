using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Core.Identity;

namespace BonakMarket.ERP.Domain;

// Fresh installations build their schema from the EF model rather than replaying all migrations.
internal sealed class ErpCustomerMappingMap : IEntityTypeConfiguration<ErpCustomerMapping>
{
    public void Configure(EntityTypeBuilder<ErpCustomerMapping> builder)
    {
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId)
            .HasConstraintName("FK_ErpCustomerMapping_Customer").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.CustomerId).HasDatabaseName("IX_ErpCustomerMapping_Customer");
        builder.HasIndex(x => new { x.CompanyCode, x.SourceCode, x.ErpCustomerId })
            .HasDatabaseName("UX_ErpCustomerMapping_External").IsUnique().HasFilter("[ErpCustomerId] IS NOT NULL");
    }
}
