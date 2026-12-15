using System.Linq;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Parsing;
using Xunit;

namespace SkyCD.Plugin.Feature.Loans.Tests;

public sealed class ContactVCardTests
{
    [Theory]
    [InlineData("foo:bar")]
    [InlineData("foo;bar:baz")]
    public void Parse_PreservesValuesAfterQuotedParameterColons(string parameter)
    {
        var input = $"""
            BEGIN:VCARD
            VERSION:3.0
            N:Doe;Jane;;;
            FN:Jane Doe
            EMAIL;TYPE=INTERNET;X-DETAIL="{parameter}":jane@example.com
            TEL;X-DETAIL="{parameter}";TYPE=FAX:+1 555 0101
            URL;X-DETAIL="{parameter}":https://example.com/jane
            END:VCARD
            """;

        var contact = Assert.Single(VCardCodec.Parse(input));

        Assert.Equal("jane@example.com", contact.Email);
        Assert.Equal("+1 555 0101", contact.Fax);
        Assert.Equal("https://example.com/jane", contact.WebPage);
    }

    [Theory]
    [InlineData("City Archives;Collections;Audio;Restoration", "City Archives, Collections, Audio, Restoration")]
    [InlineData(@"City\; Archives;;Audio;Restoration\\Lab", @"City; Archives, Audio, Restoration\Lab")]
    public void Parse_PreservesAllOrganizationUnits(string organization, string expected)
    {
        var input = $"BEGIN:VCARD\r\nVERSION:3.0\r\nN:Smith;Jane;;;\r\nFN:Jane Smith\r\nORG:{organization}\r\nEND:VCARD";

        var contact = Assert.Single(VCardCodec.Parse(input));

        Assert.Equal(expected, contact.Company);
    }

    [Theory]
    [InlineData("Doe, Jane", @"Doe\, Jane")]
    [InlineData("Jane; Doe", @"Jane\; Doe")]
    [InlineData(@"Jane\name", @"Jane\\name")]
    [InlineData("Jane\nDoe", @"Jane\nDoe")]
    public void FormattedNameImportsAndExportsVCardText(string displayName, string encodedName)
    {
        var input = $"BEGIN:VCARD\nVERSION:3.0\nN:Doe;Jane;;;\nFN:{encodedName}\nEND:VCARD";

        var contact = Assert.Single(VCardCodec.Parse(input));
        Assert.Equal(displayName, contact.DisplayName);
        Assert.Contains("FN:" + encodedName, VCardCodec.Write([contact]));
    }

    [Fact]
    public void Write_ExportsMultiplePhoneAndFaxNumbersAsSeparateProperties()
    {
        const string input = """
            BEGIN:VCARD
            VERSION:3.0
            N:Doe;Jane;;;
            FN:Jane Doe
            TEL;TYPE=WORK,VOICE:+1 555 0100
            TEL;TYPE=HOME,VOICE:+1 555 0199
            TEL;TYPE=FAX:+1 555 0101
            TEL;TYPE=FAX:+1 555 0102
            END:VCARD
            """;

        var exported = VCardCodec.Write([Assert.Single(VCardCodec.Parse(input))]);
        var telephoneLines = exported.Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.StartsWith("TEL;")).ToArray();

        Assert.Equal(["TEL;TYPE=voice:+1 555 0100", "TEL;TYPE=voice:+1 555 0199",
            "TEL;TYPE=fax:+1 555 0101", "TEL;TYPE=fax:+1 555 0102"], telephoneLines);
    }

    [Fact]
    public void Parse_PreservesTelephoneUriExtensions()
    {
        const string input = """
            BEGIN:VCARD
            VERSION:4.0
            N:Doe;Jane;;;
            FN:Jane Doe
            TEL;VALUE=uri;TYPE=work,voice:tel:+1-202-555-0100;ext=109
            TEL;VALUE=uri;TYPE=fax:tel:+1-202-555-0101;EXT=42
            END:VCARD
            """;

        var contact = Assert.Single(VCardCodec.Parse(input));

        Assert.Equal("+1-202-555-0100 ext. 109", contact.Phone);
        Assert.Equal("+1-202-555-0101 ext. 42", contact.Fax);
    }

    [Fact]
    public void Parse_ReadsStructuredContactDetails()
    {
        const string text = """
            BEGIN:VCARD
            VERSION:3.0
            N:Doe;Jane;Q.;Dr.;
            FN:Dr. Jane Doe
            ORG:Example Inc
            TITLE:CTO
            TEL;TYPE=WORK,VOICE:+1 555 0100
            TEL;TYPE=FAX:+1 555 0101
            EMAIL:jane@example.com
            URL:https://example.com/jane
            IMPP:xmpp:jane@example.com
            ADR:;;1 Main St;Springfield;IL;62701;USA
            NOTE:Met at conference\nFollow up
            END:VCARD
            """;

        var contact = Assert.Single(VCardCodec.Parse(text));

        Assert.Equal("Dr. Jane Q. Doe", contact.Name);
        Assert.Equal("Dr. Jane Doe", contact.DisplayName);
        Assert.Equal("Example Inc", contact.Company);
        Assert.Equal("CTO", contact.Position);
        Assert.Equal("+1 555 0100", contact.Phone);
        Assert.Equal("+1 555 0101", contact.Fax);
        Assert.Equal("jane@example.com", contact.Email);
        Assert.Equal("https://example.com/jane", contact.WebPage);
        Assert.Equal("xmpp:jane@example.com", contact.Messenger);
        Assert.Equal("1 Main St, Springfield, IL, 62701, USA", contact.Address);
        Assert.Equal("Met at conference\nFollow up", contact.Comments);
    }

    [Fact]
    public void WriteAndParse_PreservesAdditionalNamesSeparatelyFromDisplayName()
    {
        const string input = "BEGIN:VCARD\r\nVERSION:3.0\r\nN:Doe;Jane;Quinn;;\r\nFN:Jane Q. Doe\r\nEND:VCARD";
        var contact = Assert.Single(VCardCodec.Parse(input));
        Assert.Equal("Jane Quinn Doe", contact.Name);
        Assert.Equal("Jane Q. Doe", contact.DisplayName);

        var reimported = Assert.Single(VCardCodec.Parse(VCardCodec.Write([contact])));
        Assert.Equal(contact.Name, reimported.Name);
        Assert.Equal(contact.DisplayName, reimported.DisplayName);
    }

    [Fact]
    public void Write_ExportsImportedEmailAddressesAsSeparateProperties()
    {
        const string input = """
            BEGIN:VCARD
            VERSION:3.0
            FN:Jane Doe
            N:Doe;Jane;;;
            EMAIL;TYPE=WORK:jane@example.com
            EMAIL;TYPE=HOME:jane@example.net
            END:VCARD
            """;

        var contact = Assert.Single(VCardCodec.Parse(input));
        var output = VCardCodec.Write([contact]);

        Assert.Equal(["EMAIL:jane@example.com", "EMAIL:jane@example.net"],
            output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.StartsWith("EMAIL:")));
        Assert.Equal("jane@example.com, jane@example.net", Assert.Single(VCardCodec.Parse(output)).Email);
    }

    [Fact]
    public void WriteAndParse_RoundTripsEscapedValuesAndLongLines()
    {
        var comments = string.Join(" ", Enumerable.Repeat("Follow up about the archived collection.", 8));
        var contact = new BorrowerDocument
        {
            Id = "contact",
            Name = "Jane Doe",
            DisplayName = "Dr. Jane Doe",
            Comments = comments,
            Phone = "+1 555 0100",
            Fax = "+1 555 0101",
            Email = "jane@example.com",
            WebPage = "https://example.com",
            Messenger = "xmpp:jane@example.com",
            Address = "1 Main St; Suite 5",
            Company = "ACME; Inc",
            Position = "CTO"
        };

        var parsed = Assert.Single(VCardCodec.Parse(VCardCodec.Write([contact])));

        Assert.Equal(contact.Name, parsed.Name);
        Assert.Equal(contact.DisplayName, parsed.DisplayName);
        Assert.Equal(contact.Comments, parsed.Comments);
        Assert.Equal(contact.Phone, parsed.Phone);
        Assert.Equal(contact.Fax, parsed.Fax);
        Assert.Equal(contact.Email, parsed.Email);
        Assert.Equal(contact.WebPage, parsed.WebPage);
        Assert.Equal(contact.Messenger, parsed.Messenger);
        Assert.Equal(contact.Address, parsed.Address);
        Assert.Equal(contact.Company, parsed.Company);
        Assert.Equal(contact.Position, parsed.Position);
    }

    [Fact]
    public void Parse_UsesStructuredNameWhenFormattedNameIsMissing()
    {
        const string text = """
            BEGIN:VCARD
            VERSION:3.0
            N:Silva;Jose;;;
            END:VCARD
            """;

        var contact = Assert.Single(VCardCodec.Parse(text));

        Assert.Equal("Jose Silva", contact.Name);
        Assert.Equal("Jose Silva", contact.DisplayName);
    }

    [Fact]
    public void Parse_DecodesQuotedPrintableValues()
    {
        const string text = """
            BEGIN:VCARD
            VERSION:2.1
            FN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:Jos=C3=A9 Silva
            NOTE;ENCODING=QUOTED-PRINTABLE:Long=20note
            END:VCARD
            """;

        var contact = Assert.Single(VCardCodec.Parse(text));

        Assert.Equal("José Silva", contact.Name);
        Assert.Equal("Long note", contact.Comments);
    }

    [Theory]
    [InlineData("EMAIL")]
    [InlineData("item1.EMAIL")]
    public void Parse_PreservesEmailWhenAParameterContainsADot(string property)
    {
        var text = $"""
                    BEGIN:VCARD
                    VERSION:3.0
                    FN:Jane Doe
                    {property};TYPE=INTERNET;X-LABEL=work.example:jane@example.com
                    END:VCARD
                    """;

        var contact = Assert.Single(VCardCodec.Parse(text));

        Assert.Equal("jane@example.com", contact.Email);
    }

    [Fact]
    public void Parse_HandlesMultipleCardsAndGroupedProperties()
    {
        const string text = """
            BEGIN:VCARD
            FN:Alice
            item1.TEL:+1 555 0100
            END:VCARD
            BEGIN:VCARD
            FN:Bob
            END:VCARD
            """;

        var contacts = VCardCodec.Parse(text);

        Assert.Equal(2, contacts.Count);
        Assert.Equal("Alice", contacts[0].Name);
        Assert.Equal("+1 555 0100", contacts[0].Phone);
        Assert.Equal("Bob", contacts[1].Name);
    }
}
