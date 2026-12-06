using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Admin.Models.Shipping;

[LocalizedDisplay("Admin.Configuration.Shipping.Scheduling.Fields.")]
public class DeliveryExceptionModel
{
    [LocalizedDisplay("*Date")]
    [Required, UIHint("DateTime")]
    public DateTime? Date { get; set; }

    [LocalizedDisplay("*IsClosed")]
    public bool IsClosed { get; set; } = true;

    [LocalizedDisplay("*StartTime")]
    [StringLength(5)]
    public string StartTime { get; set; } = "08:00";

    [LocalizedDisplay("*EndTime")]
    [StringLength(5)]
    public string EndTime { get; set; } = "12:00";

    [LocalizedDisplay("*Capacity")]
    [Range(0, int.MaxValue)]
    public int Capacity { get; set; } = 10;
}
