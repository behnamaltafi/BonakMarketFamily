using BonakMarket.Web.Modelling;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Admin.Models.Customers;

/// <summary>Admin ticket summary in the selected store.</summary>
[LocalizedDisplay("Admin.CustomerFeedback.Fields.")]
public sealed record FeedbackAdminRow(
    [property: LocalizedDisplay("*Id")] int Id,
    [property: LocalizedDisplay("*CustomerId")] int CustomerId,
    [property: LocalizedDisplay("*OrderId")] int? OrderId,
    [property: LocalizedDisplay("*Subject")] string Subject,
    [property: LocalizedDisplay("*Type")] CustomerFeedbackType Type,
    [property: LocalizedDisplay("*Status")] CustomerFeedbackStatus Status,
    [property: LocalizedDisplay("*Revision")] int Revision,
    [property: LocalizedDisplay("*UpdatedOn")] DateTime UpdatedOn);

