using BonakMarket.Web.Modelling;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Admin.Models.Customers;

/// <summary>Scoped admin queue and active filters.</summary>
[LocalizedDisplay("Admin.CustomerFeedback.Fields.")]
public sealed record FeedbackAdminListModel(
    [property: LocalizedDisplay("*StoreId")] int StoreId,
    [property: LocalizedDisplay("*Status")] CustomerFeedbackStatus? Status,
    [property: LocalizedDisplay("*CustomerId")] int? CustomerId,
    [property: LocalizedDisplay("*OrderId")] int? OrderId,
    IReadOnlyList<FeedbackAdminRow> Items, int Page, int TotalPages);
