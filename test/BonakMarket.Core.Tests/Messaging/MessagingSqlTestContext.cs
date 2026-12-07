using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Core.Tests.Messaging;

// Exercise the real scoped SmartDbContext save path without global application
// settings or all unrelated commerce entities. Uses native model conventions.
internal sealed class MessagingSqlTestContext(DbContextOptions<MessagingSqlTestContext> options)
    : SmartDbContext(options)
{
    protected override void OnConfiguring(DbContextOptionsBuilder builder)
    {
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Conventions.Remove(typeof(DbSetFindingConvention));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MessagingTestRecord>();
        CreateModel(modelBuilder, new[] { typeof(OutboxMessage).Assembly });
    }
}
