using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Rendering;
using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Admin.Models.Shipping;

[LocalizedDisplay("Admin.Configuration.Shipping.Scheduling.Fields.")]
public class DeliveryScheduleEditModel : ModelBase
{
    [Range(1, int.MaxValue)]
    public int StoreId { get; set; }

    [Range(1, int.MaxValue)]
    public int ShippingMethodId { get; set; }

    [Range(0, int.MaxValue)]
    public int Version { get; set; }

    [LocalizedDisplay("*IsActive")]
    public bool IsActive { get; set; }

    [LocalizedDisplay("*IsSelectionRequired")]
    public bool IsSelectionRequired { get; set; }

    [LocalizedDisplay("*MinimumLeadTimeMinutes")]
    [Range(0, 129600)]
    public int MinimumLeadTimeMinutes { get; set; } = 120;

    [LocalizedDisplay("*MaxBookingDays")]
    [Range(1, 90)]
    public int MaxBookingDays { get; set; } = 7;

    [LocalizedDisplay("*ReservationTimeoutMinutes")]
    [Range(1, 120)]
    public int ReservationTimeoutMinutes { get; set; } = 15;

    [LocalizedDisplay("*TimeZoneId")]
    [Required, StringLength(128)]
    public string TimeZoneId { get; set; } = "Asia/Tehran";

    [LocalizedDisplay("*WeeklyRules")]
    public List<DeliveryWeeklyRuleModel> WeeklyRules { get; set; } = new();

    [LocalizedDisplay("*Exceptions")]
    public List<DeliveryExceptionModel> Exceptions { get; set; } = new();

    [ValidateNever]
    public string MethodName { get; set; }

    [ValidateNever]
    public List<SelectListItem> StoreChoices { get; set; } = new();

    [ValidateNever]
    public List<DeliverySlot> Slots { get; set; } = new();
}
