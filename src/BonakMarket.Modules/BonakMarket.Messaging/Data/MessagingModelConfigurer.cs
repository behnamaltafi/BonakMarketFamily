using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Data;

internal sealed class MessagingModelConfigurer : IDbContextConfigurationSource<SmartDbContext>
{
    public void Configure(IServiceProvider services, DbContextOptionsBuilder builder)
        => builder.UseDbFactory(factory => factory.AddModelAssembly(typeof(OutboxMessage).Assembly));
}
