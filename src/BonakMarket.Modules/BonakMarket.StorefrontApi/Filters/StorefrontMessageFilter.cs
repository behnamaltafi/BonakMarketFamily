using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using BonakMarket.Identity.Filters;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Filters;

/// <summary>Localizes display messages at the HTTP boundary, after revision calculation and business validation.</summary>
internal sealed class StorefrontMessageFilter(Lazy<CustomerApiWarningLocalizer> localization) : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!context.HttpContext.Request.Path.StartsWithSegments("/api/storefront/v1") ||
            context.Result is not ObjectResult result || result.Value is ProblemDetails || result.StatusCode is >= 400)
            return;

        result.Value = Localize(result.Value);
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    internal object Localize(object value) => value switch
    {
        CartStateDto cart => Cart(cart),
        WishlistStateDto wishlist => Wishlist(wishlist),
        CartTransferDto transfer => transfer with { Cart = Cart(transfer.Cart), Wishlist = Wishlist(transfer.Wishlist) },
        CheckoutReadinessDto readiness => readiness with { BlockerMessages = Blockers(readiness.Blockers) },
        CheckoutSessionDto session => Checkout(session),
        ProductQuoteDto quote => Quote(quote),
        SavedListCopyResultDto copy => copy with
        {
            Cart = copy.Cart == null ? null : Cart(copy.Cart),
            Items = copy.Items.Select(CopyLine).ToArray()
        },
        ReturnCreatedDto returned => Return(returned),
        _ => value
    };

    private CartStateDto Cart(CartStateDto cart)
    {
        var warnings = localization.Value.Translate(cart.Warnings);
        return cart with
        {
            Items = cart.Items.Select(Line).ToArray(),
            Checkout = cart.Checkout with { BlockerMessages = Blockers(cart.Checkout.Blockers) },
            Warnings = warnings.Warnings,
            WarningMessages = warnings.Messages
        };
    }

    private WishlistStateDto Wishlist(WishlistStateDto wishlist)
    {
        var warnings = localization.Value.Translate(wishlist.Warnings);
        return wishlist with
        {
            Items = wishlist.Items.Select(Line).ToArray(),
            Warnings = warnings.Warnings,
            WarningMessages = warnings.Messages
        };
    }

    private CartLineDto Line(CartLineDto line)
    {
        var warnings = localization.Value.Translate(line.Warnings);
        return line with { Warnings = warnings.Warnings, WarningMessages = warnings.Messages };
    }

    private CheckoutSessionDto Checkout(CheckoutSessionDto session)
    {
        var warnings = localization.Value.Translate(session.Warnings);
        return session with
        {
            BlockerMessages = Blockers(session.Blockers),
            Warnings = warnings.Warnings,
            WarningMessages = warnings.Messages
        };
    }

    private ProductQuoteDto Quote(ProductQuoteDto quote)
    {
        var warnings = localization.Value.Translate(quote.Warnings);
        return quote with
        {
            Message = quote.Code == null ? null : CustomerApiWarningLocalizer.CodeMessage(quote.Code),
            Warnings = warnings.Warnings,
            WarningMessages = warnings.Messages
        };
    }

    private SavedListCopyLineDto CopyLine(SavedListCopyLineDto line)
    {
        var warnings = localization.Value.Translate(line.Warnings);
        return line with
        {
            Message = line.Code == null ? null : CustomerApiWarningLocalizer.CodeMessage(line.Code),
            Warnings = warnings.Warnings,
            WarningMessages = warnings.Messages
        };
    }

    private ReturnCreatedDto Return(ReturnCreatedDto returned)
    {
        var warnings = localization.Value.Translate(returned.Warnings);
        return returned with { Warnings = warnings.Warnings, WarningMessages = warnings.Messages };
    }

    private static IReadOnlyList<string> Blockers(IEnumerable<string> blockers)
        => blockers.Select(CustomerApiWarningLocalizer.CodeMessage).ToArray();
}
