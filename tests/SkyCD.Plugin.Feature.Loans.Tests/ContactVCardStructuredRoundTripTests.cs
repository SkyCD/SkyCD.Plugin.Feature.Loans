using System.Linq;
using SkyCD.Plugin.Feature.Loans.Parsing;
using Xunit;

namespace SkyCD.Plugin.Feature.Loans.Tests;

public sealed class ContactVCardStructuredRoundTripTests
{
    [Fact]
    public void ParseAndWrite_PreservesStructuredNameAddressAndOrganization()
    {
        const string input = """
            BEGIN:VCARD
            VERSION:3.0
            N:Žukauskaitė;Ieva;;;
            FN:Ieva Žukauskaitė
            ORG:Example Laboratory;Collections
            ADR;TYPE=WORK:;;10 Sample Street;Vilnius;;01234;Lithuania
            END:VCARD
            """;
        var contact = Assert.Single(VCardCodec.Parse(input));

        var exported = VCardCodec.Write([contact]);

        Assert.Contains("N:Žukauskaitė;Ieva;;;", exported);
        Assert.Contains("ORG:Example Laboratory;Collections", exported);
        Assert.Contains("ADR;TYPE=work:;;10 Sample Street;Vilnius;;01234;Lithuania", exported);

        var reimported = Assert.Single(VCardCodec.Parse(exported));
        Assert.Equal("Ieva Žukauskaitė", reimported.Name);
        Assert.Equal("Ieva Žukauskaitė", reimported.DisplayName);
        Assert.Equal("Example Laboratory, Collections", reimported.Company);
        Assert.Equal("10 Sample Street, Vilnius, 01234, Lithuania", reimported.Address);
        Assert.Equal(32, Assert.Single(reimported.VCardAddresses).Type);
        Assert.Equal("Ieva", reimported.VCardName!.GivenName);
        Assert.Equal("Žukauskaitė", reimported.VCardName.FamilyName);
        Assert.Equal("Collections", reimported.VCardOrganization!.PrimaryUnit);
    }
}
