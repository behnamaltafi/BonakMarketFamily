using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;

namespace BonakMarket.Core.Tests.Checkout.ShoppingLists;

[TestFixture]
public sealed class ShoppingListAccessTests
{
    [Test]
    public void Guest_and_inactive_customer_cannot_open_a_list()
    {
        var factory = new Mock<IDbContextFactory<SmartDbContext>>(MockBehavior.Strict);
        var permissions = new Mock<IPermissionService>(MockBehavior.Strict);
        var service = new ShoppingListService(factory.Object, permissions.Object,
            Mock.Of<IAclService>(), Mock.Of<IStoreMappingService>());
        var guest = new Customer { Id = 1, Active = true };
        var inactive = new Customer { Id = 2, Active = false };

        foreach (var customer in new[] { guest, inactive })
        {
            var error = Assert.ThrowsAsync<ShoppingListException>(() => service.GetAsync(customer, 1, 1, 0, 20, CancellationToken.None));
            Assert.That(error.Error, Is.EqualTo(ShoppingListError.AccessDenied));
        }

        factory.VerifyNoOtherCalls();
        permissions.VerifyNoOtherCalls();
    }

    [Test]
    public void Registered_customer_without_wishlist_permission_is_denied_before_database_access()
    {
        var factory = new Mock<IDbContextFactory<SmartDbContext>>(MockBehavior.Strict);
        var permissions = new Mock<IPermissionService>(MockBehavior.Strict);
        var customer = new Customer { Id = 1, Active = true };
        customer.CustomerRoleMappings.Add(new CustomerRoleMapping
        {
            CustomerRole = new CustomerRole { Active = true, SystemName = SystemCustomerRoleNames.Registered }
        });
        permissions.Setup(x => x.AuthorizeAsync(Permissions.Cart.AccessWishlist, customer, false)).ReturnsAsync(false);
        var service = new ShoppingListService(factory.Object, permissions.Object,
            Mock.Of<IAclService>(), Mock.Of<IStoreMappingService>());

        var error = Assert.ThrowsAsync<ShoppingListException>(() => service.ListAsync(customer, 1, 0, 20));
        Assert.That(error.Error, Is.EqualTo(ShoppingListError.AccessDenied));
        factory.VerifyNoOtherCalls();
    }
}
