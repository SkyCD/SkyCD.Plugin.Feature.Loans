namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed class BorrowerVCardName
{
    public string FamilyName { get; set; } = string.Empty;

    public string GivenName { get; set; } = string.Empty;

    public string AdditionalNames { get; set; } = string.Empty;

    public string HonorificPrefix { get; set; } = string.Empty;

    public string HonorificSuffix { get; set; } = string.Empty;
}
