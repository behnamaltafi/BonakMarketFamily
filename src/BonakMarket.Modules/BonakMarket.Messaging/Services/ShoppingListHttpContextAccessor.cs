using Microsoft.AspNetCore.Http;

namespace BonakMarket.Messaging.Services;

// Explicitly absent request: no scheduler cookies, headers or HTTP request-cache entries.
internal sealed class ShoppingListHttpContextAccessor : IHttpContextAccessor
{
    public HttpContext HttpContext
    {
        get => null;
        set => throw new InvalidOperationException("Saved-list evaluation has no HTTP request.");
    }
}
