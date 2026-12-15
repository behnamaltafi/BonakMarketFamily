using BonakMarket.Web.Modelling;
namespace BonakMarket.Admin.Models.Customers;

/// <summary>One message in the admin conversation view.</summary>
[LocalizedDisplay("Admin.CustomerFeedback.Fields.")]
public sealed record FeedbackAdminMessage(
    [property: LocalizedDisplay("*SenderId")] int? SenderId,
    [property: LocalizedDisplay("*IsStaff")] bool IsStaff,
    [property: LocalizedDisplay("*Message")] string Message,
    [property: LocalizedDisplay("*CreatedOn")] DateTime CreatedOn);
