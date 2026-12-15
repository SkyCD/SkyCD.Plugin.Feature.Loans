namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed class BorrowerVCardAddress
{
    public string PostOfficeBox { get; set; } = string.Empty;

    public string ApartmentOrSuiteNumber { get; set; } = string.Empty;

    public string StreetAddress { get; set; } = string.Empty;

    public string CityOrLocality { get; set; } = string.Empty;

    public string StateOrProvinceOrRegion { get; set; } = string.Empty;

    public string PostalOrZipCode { get; set; } = string.Empty;

    public string Country { get; set; } = string.Empty;

    public int Type { get; set; }
}
