using System;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Exact native store URL, including path base; no primary-store fallback or cookie override.</summary>
internal static class OnlinePaymentCallbackOrigin
{
    internal static bool Matches(Uri storeOrigin, Guid paymentId, string provider, Uri actual)
    {
        if (actual == null || !actual.IsAbsoluteUri || actual.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(actual.UserInfo) || !string.IsNullOrEmpty(actual.Query) ||
            !string.IsNullOrEmpty(actual.Fragment))
        {
            return false;
        }

        try
        {
            var expected = OnlinePaymentPolicy.BuildCallbackUrl(storeOrigin, paymentId, provider);
            return string.Equals(expected.IdnHost, actual.IdnHost, StringComparison.OrdinalIgnoreCase) &&
                expected.Port == actual.Port &&
                string.Equals(expected.AbsolutePath, actual.AbsolutePath, StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
