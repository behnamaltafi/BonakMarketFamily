using BonakMarket.Core.Messaging;

namespace BonakMarket.Core.Data;

public partial class SmartDbContext
{
    /// <summary>Private customer order notifications.</summary>
    public DbSet<CustomerNotification> CustomerNotifications { get; set; }
    public DbSet<Campaign> Campaigns { get; set; }
    public DbSet<EmailAccount> EmailAccounts { get; set; }
    public DbSet<MessageTemplate> MessageTemplates { get; set; }
    public DbSet<NewsletterSubscription> NewsletterSubscriptions { get; set; }
    public DbSet<QueuedEmail> QueuedEmails { get; set; }
    public DbSet<QueuedEmailAttachment> QueuedEmailAttachments { get; set; }
}