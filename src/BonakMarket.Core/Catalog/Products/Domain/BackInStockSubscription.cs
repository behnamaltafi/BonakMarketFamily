using Microsoft.EntityFrameworkCore.Infrastructure;
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Catalog.Products;

/// <summary>
/// Represents a back in stock subscription.
/// </summary>
[Index(nameof(Channel), nameof(QueuedOnUtc), nameof(StoreId), nameof(Id), Name = "IX_StockSubscription_Channel_Queue")]
public partial class BackInStockSubscription : BaseEntity
{
    /// <summary>
    /// Gets or sets the store identifier.
    /// </summary>
    public int StoreId { get; set; }

    /// <summary>The selected channel; existing subscriptions retain native email delivery.</summary>
    public StockNotificationChannel Channel { get; set; } = StockNotificationChannel.Email;

    /// <summary>UTC time when a durable SMS delivery was staged, or null while awaiting stock.</summary>
    public DateTime? QueuedOnUtc { get; set; }

    /// <summary>
		/// Gets or sets the product identifier.
    /// </summary>
		public int ProductId { get; set; }

    private Product _product;
    /// <summary>
    /// Gets or sets the product.
    /// </summary>
    public Product Product
    {
        get => _product ?? LazyLoader.Load(this, ref _product);
        set => _product = value;
    }

    /// <summary>
    /// Gets or sets the customer identifier.
    /// </summary>
    public int CustomerId { get; set; }

    private Customer _customer;
    /// <summary>
    /// Gets or sets the customer.
    /// </summary>
    public Customer Customer
    {
        get => _customer ?? LazyLoader.Load(this, ref _customer);
        set => _customer = value;
    }

    /// <summary>
    /// Gets or sets the date of instance creation.
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }
}