using BonakMarket.Core.Messaging;

namespace BonakMarket.Core.Data;

public partial class SmartDbContext
{
    /// <summary>Private feedback conversations.</summary>
    public DbSet<CustomerFeedback> CustomerFeedbacks { get; set; }
    /// <summary>Messages belonging to private feedback conversations.</summary>
    public DbSet<CustomerFeedbackMessage> CustomerFeedbackMessages { get; set; }
}
