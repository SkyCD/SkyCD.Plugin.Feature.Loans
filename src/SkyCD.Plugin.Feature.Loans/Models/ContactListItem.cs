namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed record ContactListItem(string Id, string Name, string DisplayLabel)
{
    public bool HasDistinctDisplayLabel => Name != DisplayLabel;
}
