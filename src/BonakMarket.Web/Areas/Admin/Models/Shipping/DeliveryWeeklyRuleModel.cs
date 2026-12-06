using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Admin.Models.Shipping;

[LocalizedDisplay("Admin.Configuration.Shipping.Scheduling.Fields.")]
public class DeliveryWeeklyRuleModel
{
    [LocalizedDisplay("*DayOfWeek")]
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Saturday;

    [LocalizedDisplay("*StartTime")]
    [Required, StringLength(5)]
    public string StartTime { get; set; } = "08:00";

    [LocalizedDisplay("*EndTime")]
    [Required, StringLength(5)]
    public string EndTime { get; set; } = "12:00";

    [LocalizedDisplay("*Capacity")]
    [Range(1, int.MaxValue)]
    public int Capacity { get; set; } = 10;
}
