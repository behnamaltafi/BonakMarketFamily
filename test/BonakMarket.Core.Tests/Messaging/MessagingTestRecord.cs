using BonakMarket.Domain;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Tests.Messaging;

[Hookable(false)]
public sealed class MessagingTestRecord : BaseEntity
{
    public string Name { get; set; }
}
