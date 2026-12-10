namespace BonakMarket.Admin.Models.Common;

/// <summary>
/// Represents a city in the country administration grid.
/// </summary>
[LocalizedDisplay("Admin.Configuration.Countries.Cities.")]
public class CityModel : EntityModelBase
{
    [LocalizedDisplay("*Name")]
    public string Name { get; set; }

    [LocalizedDisplay("Admin.Configuration.Countries.States.Fields.Published")]
    public bool Published { get; set; }

    [LocalizedDisplay("Common.DisplayOrder")]
    public int DisplayOrder { get; set; }

    public string EditUrl { get; set; }
}
