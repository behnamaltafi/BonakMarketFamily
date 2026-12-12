using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.StorefrontApi.Filters;

/// <summary>Maps only expected shopping-list rejections to the storefront error contract.</summary>
internal sealed class SavedListExceptionFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not ShoppingListException exception)
            return;

        var (status, code) = exception.Error switch
        {
            ShoppingListError.AccessDenied => (403, "permission_denied"),
            ShoppingListError.NotFound => (404, "saved_list_not_found"),
            ShoppingListError.ProductUnavailable => (404, "product_not_found"),
            ShoppingListError.InvalidName => (400, "invalid_saved_list_name"),
            ShoppingListError.InvalidQuantity => (400, "invalid_quantity"),
            ShoppingListError.InvalidSelection => (400, "invalid_variants"),
            ShoppingListError.DuplicateName => (409, "saved_list_name_exists"),
            ShoppingListError.ListLimitReached => (409, "saved_list_limit_reached"),
            ShoppingListError.ItemLimitReached => (409, "saved_list_item_limit_reached"),
            ShoppingListError.Conflict => (409, "saved_list_conflict"),
            _ => (500, "saved_list_error")
        };
        context.Result = new ObjectResult(new ProblemDetails { Status = status, Title = code })
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" }
        };
        context.ExceptionHandled = true;
    }
}
