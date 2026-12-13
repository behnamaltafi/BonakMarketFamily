using BonakMarket.Web.Modelling;
using System.ComponentModel.DataAnnotations;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Admin.Models.Customers;

/// <summary>Only client-editable reply fields are bound.</summary>
[LocalizedDisplay("Admin.CustomerFeedback.Fields.")]
public sealed class FeedbackAdminReplyModel
{
    [LocalizedDisplay("*Revision"), Range(1, int.MaxValue)]
    public int Revision { get; set; }

    [LocalizedDisplay("*Message"), Required, StringLength(CustomerFeedback.MessageLimit)]
    public string Message { get; set; }
}
