using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using BonakMarket.Core.Localization;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Bank browser returns are anonymous, correlated observations, not proof of payment.</summary>
[AllowAnonymous, IgnoreAntiforgeryToken]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(16384)]
[RequestFormLimits(ValueCountLimit = 32, KeyLengthLimit = 64, ValueLengthLimit = 1024)]
public sealed class PaymentCallbackController(StorefrontPaymentEndpoints endpoints, ILocalizationService localization) : ControllerBase
{
    [HttpPost("payments/callback/pardakhtnovin/{paymentId:guid}")]
    public Task<IActionResult> PardakhtNovin(Guid paymentId, CancellationToken ct)
        => ReceiveFormAsync(OnlineCheckoutPolicy.PardakhtNovin, paymentId, ct);

    [HttpGet("payments/callback/zarinpal/{paymentId:guid}")]
    public async Task<IActionResult> Zarinpal(Guid paymentId, CancellationToken ct)
    {
        SetSecurityHeaders();
        if (!Request.IsHttps) return BadRequest();
        if (!OnlineCheckoutPolicy.IsReleased(OnlineCheckoutPolicy.Zarinpal)) return StatusCode(503);
        if (Request.ContentLength is > 0 || Request.Headers.ContainsKey("Transfer-Encoding") ||
            Request.QueryString.Value?.Length > 4096 || Request.Query.Count > 32)
        {
            return BadRequest();
        }

        return await ObserveAsync(OnlineCheckoutPolicy.Zarinpal, paymentId, Request.Query, ct);
    }

    [HttpPost("payments/callback/behpardakht/{paymentId:guid}")]
    public Task<IActionResult> Behpardakht(Guid paymentId, CancellationToken ct)
        => ReceiveFormAsync(OnlineCheckoutPolicy.Behpardakht, paymentId, ct);

    private async Task<IActionResult> ReceiveFormAsync(string provider, Guid paymentId, CancellationToken ct)
    {
        SetSecurityHeaders();
        if (!Request.IsHttps) return BadRequest();
        if (!OnlineCheckoutPolicy.IsReleased(provider)) return StatusCode(503);
        if (Request.QueryString.HasValue || Request.ContentLength > 16384 ||
            !string.Equals(Request.ContentType?.Split(';', 2)[0].Trim(),
                "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest();
        }

        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync(ct);
        }
        catch (InvalidDataException)
        {
            return BadRequest();
        }
        catch (BadHttpRequestException)
        {
            return BadRequest();
        }

        return await ObserveAsync(provider, paymentId, form, ct);
    }

    private async Task<IActionResult> ObserveAsync(string provider, Guid paymentId,
        IEnumerable<KeyValuePair<string, StringValues>> fields, CancellationToken ct)
    {
        // Build only the request origin/path; the query/body never becomes a redirect target.
        if (paymentId == Guid.Empty || !Uri.TryCreate(UriHelper.BuildAbsolute(Request.Scheme,
            Request.Host, Request.PathBase, Request.Path), UriKind.Absolute, out var actual))
        {
            return BadRequest();
        }

        try
        {
            var outcome = await endpoints.ObserveAsync(provider, paymentId, actual, fields, ct);
            if (outcome == OnlinePaymentCallbackOutcome.InvalidCorrelation) return BadRequest();
            if (outcome == OnlinePaymentCallbackOutcome.NotReady) return StatusCode(503);

            // Fixed same-origin result page. Never echo bank status, fields, payment IDs,
            // card data or arbitrary return URLs. The authenticated API is authoritative.
            Response.Headers.Location = new Uri(actual, "../../result").AbsoluteUri;
            return StatusCode(303);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // The request may already have reached the PSP; no retry or financial mutation here.
            return StatusCode(503);
        }
    }

    [HttpGet("payments/result")]
    public IActionResult Result()
    {
        SetSecurityHeaders();
        if (!Request.IsHttps) return BadRequest();
        const string fallback = "Payment status is not confirmed by this page. Return to the shop or app to check your order.";
        var message = localization.GetResource("Plugins.PaymentGateway.Callback.ReturnMessage",
            logIfNotFound: false, defaultValue: fallback);
        return Content(message, "text/plain; charset=utf-8");
    }

    private void SetSecurityHeaders()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    }
}
