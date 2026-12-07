using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace BonakMarket.Admin.Models.Shipping;

[LocalizedDisplay("Admin.Orders.DeliveryReschedule.")]
public class DeliveryRescheduleModel : ModelBase
{
    [Range(1, int.MaxValue)]
    public int OrderId { get; set; }

    [Range(1, int.MaxValue)]
    public int Version { get; set; }

    [LocalizedDisplay("*NewWindow")]
    [Range(1, int.MaxValue)]
    public int SlotId { get; set; }

    [LocalizedDisplay("*Reason")]
    [Required, StringLength(500)]
    public string Reason { get; set; }

    [ValidateNever]
    public string CurrentWindow { get; set; }

    [ValidateNever]
    public List<SelectListItem> Choices { get; set; } = new();
}
