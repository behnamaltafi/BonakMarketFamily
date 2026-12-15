using BonakMarket.Identity.CustomerApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace BonakMarket.StorefrontApi.Swagger;

/// <summary>Shared error component and illustrative response examples scoped to the storefront document.</summary>
internal static class StorefrontResponseExamples
{
    internal const string ProblemSchemaId = "StorefrontProblemDetails";
    private const string EmptyPage = """{"items":[],"page":1,"pageSize":20,"totalCount":0,"totalPages":0,"hasNextPage":false,"hasPreviousPage":false}""";

    internal static void Apply(OpenApiDocument document)
    {
        foreach (var path in document.Paths.Values)
        foreach (var operation in path.Operations.Values)
        foreach (var response in operation.Responses)
        {
            if (response.Value.Content.TryGetValue("application/problem+json", out var problem) &&
                int.TryParse(response.Key, out int status) && status is >= 400 and < 600 &&
                response.Value.Extensions.TryGetValue(StorefrontErrorResponses.Extension, out var extension) &&
                extension is OpenApiArray { Count: > 0 } codes)
            {
                // Use the existing operation schema as the sole shared component. Identity and
                // integration documents are generated separately and never pass through here.
                if (!document.Components.Schemas.ContainsKey(ProblemSchemaId))
                {
                    CustomerErrorDocumentation.Describe(problem.Schema);
                    document.Components.Schemas.Add(ProblemSchemaId, problem.Schema);
                }

                problem.Schema = new OpenApiSchema
                {
                    Reference = new OpenApiReference { Type = ReferenceType.Schema, Id = ProblemSchemaId }
                };
                problem.Example = new OpenApiObject
                {
                    ["status"] = new OpenApiInteger(status),
                    ["code"] = codes[0],
                    ["title"] = codes[0],
                    ["message"] = new OpenApiString(CustomerErrorMessages.Get(((OpenApiString)codes[0]).Value, false)),
                    ["traceId"] = new OpenApiString("example-trace-id")
                };
            }

            if (response.Key.StartsWith("2", StringComparison.Ordinal) &&
                response.Value.Content.TryGetValue("application/json", out var json))
            {
                var example = Example(json.Schema);
                if (example != null)
                    json.Example = StorefrontOperationDocumentation.Json(example);
            }
        }
    }

    private static string Example(OpenApiSchema schema)
    {
        var name = schema?.Reference?.Id;
        if (name == "CustomerNotificationDtoPageDto")
            return """{"items":[{"id":12,"type":"shopping_list_price_drop","title":"Price drop","message":"Check your saved list.","createdOnUtc":"2030-01-01T10:00:00Z","readOnUtc":null,"orderId":null,"productId":37,"shoppingListId":12,"shoppingListItemId":33}],"page":1,"pageSize":20,"totalCount":1,"totalPages":1,"hasNextPage":false,"hasPreviousPage":false}""";
        if (name?.EndsWith("PageDto", StringComparison.Ordinal) == true)
            return EmptyPage;
        if (schema?.Type == "array")
            return "[]";

        return name switch
        {
            "FreeShippingProgressDto" => """{"thresholdEnabled":true,"shippingRequired":true,"currencyCode":"IRT","taxInclusive":true,"thresholdAmount":10000000,"subtotal":8000000,"remainingAmount":2000000,"thresholdExceeded":false,"countryApplicable":true,"isFreeShipping":false}""",
            "GuestCartCreatedDto" => """{"guestCartToken":"EXAMPLE_ONLY","expiresOnUtc":"2030-01-01T10:00:00Z"}""",
            "CartStateDto" => """{"revision":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","items":[],"summary":{"itemCount":0,"totalQuantity":0,"activeQuantity":0,"currencyCode":null,"subTotal":null,"subTotalDiscountAmount":null,"subTotalAfterDiscount":null,"orderDiscountAmount":null,"shippingAmount":null,"taxAmount":null,"taxInclusive":null,"giftCardAmount":null,"rewardPointsAmount":null,"redeemedRewardPoints":null,"creditBalanceAmount":null,"estimatedTotal":null,"payableTotal":null},"appliedCoupon":null,"appliedGiftCards":[],"useRewardPoints":false,"checkout":{"canStart":false,"shippingRequired":false,"blockers":["cart_empty","authentication_required"]},"warnings":[],"cartType":"guest"}""",
            "SavedListNotificationPreferencesDto" => """{"backInStock":true,"priceDrop":true,"discount":false}""",
            "SavedListSummaryDto" => """{"id":12,"name":"Weekly purchase","itemCount":0,"createdOnUtc":"2030-01-01T10:00:00Z","updatedOnUtc":"2030-01-01T10:00:00Z"}""",
            "SavedListDetailDto" => """{"list":{"id":12,"name":"Weekly purchase","itemCount":0,"createdOnUtc":"2030-01-01T10:00:00Z","updatedOnUtc":"2030-01-01T10:00:00Z"},"items":""" + EmptyPage + "}",
            "SavedListItemDto" => """{"id":15,"productId":37,"quantity":2,"variants":[],"product":null,"createdOnUtc":"2030-01-01T10:00:00Z","updatedOnUtc":"2030-01-01T10:00:00Z"}""",
            "SavedListCopyResultDto" => """{"status":"partial","items":[{"itemId":15,"productId":37,"status":"added","code":null,"warnings":[]},{"itemId":16,"productId":38,"status":"rejected","code":"cart_validation_failed","warnings":[]},{"itemId":17,"productId":39,"status":"not_attempted","code":null,"warnings":[]}],"cart":null,"reloadCartRequired":true}""",
            "WishlistStateDto" => """{"revision":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","items":[],"itemCount":0,"totalQuantity":0,"warnings":[]}""",
            "ProductQuoteDto" => """{"productId":37,"quantity":2,"isValid":true,"code":null,"pricing":{"currencyCode":"IRT","unitPrice":50000,"regularUnitPrice":55000,"lineTotal":100000,"discountAmount":10000,"lineDiscountAmount":10000,"taxInclusive":true},"warnings":[],"requiresCartValidation":true}""",
            "CheckoutAttributesDto" => """{"revision":1,"configurationRevision":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","isComplete":false,"attributes":[{"id":12,"name":"Paper invoice","required":true,"multiple":false,"values":[{"id":21,"name":"Yes","preSelected":false},{"id":22,"name":"No","preSelected":true}],"selectedValueIds":[]}]}""",
            "CheckoutReviewPreparedDto" => """{"sessionId":"00000000-0000-4000-8000-000000000001","revision":6}""",
            "CheckoutReviewDto" => """{"sessionId":"00000000-0000-4000-8000-000000000001","revision":6,"currencyCode":"IRT","payableTotal":125000,"cartFingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","canConfirm":true,"deliverySelection":null}""",
            "CheckoutConfirmationDto" => """{"sessionId":"00000000-0000-4000-8000-000000000001","status":"requiresReconciliation","orderId":null,"orderNumber":null,"paymentStatus":null,"requiresReconciliation":true,"nextAction":"pollConfirmation"}""",
            "CheckoutDeliverySlotsDto" => """{"isEnabled":true,"isRequired":true,"timeZoneId":"Asia/Tehran","days":[{"date":"2030-01-01","slots":[{"id":15,"startUtc":"2030-01-01T05:30:00Z","endUtc":"2030-01-01T07:30:00Z","isAvailable":true}]}],"selectedSlot":null}""",
            "StorefrontPaymentDto" => """{"paymentId":"00000000-0000-4000-8000-000000000002","orderId":37,"provider":"Example.Payment","amount":1250000,"currencyCode":"IRR","status":"awaiting_payment","applicationStatus":"not_applied","orderPaymentStatus":{"id":10,"code":"pending","title":"Pending"},"isOrderPaid":false,"requiresReconciliation":false,"createdOnUtc":"2030-01-01T05:00:00Z","updatedOnUtc":"2030-01-01T05:01:00Z","redirectUrl":null,"nextAction":"pollStatus"}""",
            "FeedbackSummaryDto" => """{"id":12,"subject":"Delivery question","type":5,"status":1,"orderId":37,"revision":1,"createdOnUtc":"2030-01-01T10:00:00Z","updatedOnUtc":"2030-01-01T10:00:00Z","closedOnUtc":null}""",
            "FeedbackDetailDto" => """{"feedback":{"id":12,"subject":"Delivery question","type":5,"status":1,"orderId":37,"revision":1,"createdOnUtc":"2030-01-01T10:00:00Z","updatedOnUtc":"2030-01-01T10:00:00Z","closedOnUtc":null},"messages":{"items":[{"id":15,"isStaff":false,"message":"When will my order arrive?","createdOnUtc":"2030-01-01T10:00:00Z"}],"page":1,"pageSize":20,"totalCount":1,"totalPages":1,"hasNextPage":false,"hasPreviousPage":false}}""",
            "NotificationUnreadCountDto" => """{"unreadCount":2}""",
            "NotificationPreferencesDto" => """{"items":[{"category":"order_status","channel":"in_app","enabled":true,"allowedByStorePolicy":true}]}""",
            "StockNotificationChannelStateDto" => """{"productId":37,"subscription":{"id":12,"productId":37,"channel":"in_app","createdOnUtc":"2030-01-01T10:00:00Z","queued":false},"availableChannels":["email","in_app","sms"]}""",
            "StockSubscriptionChannelDto" => """{"id":12,"productId":37,"channel":"sms","createdOnUtc":"2030-01-01T10:00:00Z","queued":false}""",
            "NotificationPreferenceDto" => """{"category":"order_status","channel":"in_app","enabled":false,"allowedByStorePolicy":true}""",
            "OrderCancellationDto" => """{"orderId":37,"orderStatus":{"id":40,"code":"cancelled","title":"Cancelled"}}""",
            "ReturnCreatedDto" => """{"orderId":37,"returnIds":[15],"items":[{"id":15,"orderItemId":42,"quantity":1,"reasonForReturn":"Example reason","requestedAction":"Example action","customerComments":null,"statusId":0,"createdOnUtc":"2030-01-01T05:00:00Z","status":{"id":0,"code":"pending","title":"Pending"},"orderId":37,"productId":37}],"warnings":[]}""",
            "RewardPointsDto" => """{"balance":0,"history":""" + EmptyPage + "}",
            _ => null
        };
    }
}
