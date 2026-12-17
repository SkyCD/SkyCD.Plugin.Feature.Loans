namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed record BorrowerContactMethod(string Kind, string Value)
{
    public BorrowerContactMethod() : this(string.Empty, string.Empty) { }

    internal const string Phone = "tel";
    internal const string Fax = "fax";
    internal const string Email = "email";
    internal const string Web = "url";
    internal const string Messenger = "im";
}
