using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using SkyCD.Text.Encodings;
using SkyCD.Plugin.Feature.Loans.Models;
using vCardLib.Deserialization;
using vCardLib.Enums;
using vCardLib.Models;
using vCardLib.Serialization;

namespace SkyCD.Plugin.Feature.Loans.Parsing;

/// <summary>
/// Maps vCard contact exchange onto <see cref="BorrowerDocument"/> using vCardLib,
/// normalizing the legacy 2.1 quirks the library does not tolerate: missing
/// VERSION, grouped properties, unterminated cards and quoted-printable values,
/// and canonicalizing case-insensitive property names.
/// </summary>
public static class VCardCodec
{
    private const string ContactMethodsProperty = "X-SKYCD-CONTACT-METHODS";

    public static IReadOnlyList<BorrowerDocument> Parse(string text)
    {
        var contacts = new List<BorrowerDocument>();
        foreach (var card in SplitCards(Unfold(text)))
        {
            var company = FormatOrganization(card.FirstOrDefault(line => IsProperty(line, "ORG")));
            foreach (var parsed in ParseCard(BuildCard(card)))
            {
                var contact = Map(parsed, company);
                Normalize(contact);
                RestoreContactMethods(contact, card);
                if (contact.Name.Length > 0)
                {
                    contacts.Add(contact);
                }
            }
        }

        return contacts;
    }

    public static string Write(IEnumerable<BorrowerDocument> contacts) =>
        vCardSerializer.Serialize(contacts.Select(ToCard).ToArray(), vCardVersion.v3);

    private static IEnumerable<IReadOnlyList<string>> SplitCards(IEnumerable<string> lines)
    {
        List<string>? current = null;
        foreach (var line in lines)
        {
            if (line.Equals("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase))
            {
                current = ["BEGIN:VCARD"];
                continue;
            }

            if (line.Equals("END:VCARD", StringComparison.OrdinalIgnoreCase))
            {
                if (current is null)
                {
                    continue;
                }

                current.Add("END:VCARD");
                yield return current;
                current = null;
                continue;
            }

            if (current is not null && TryNormalizeProperty(line, out var property))
            {
                current.Add(property);
            }
        }
    }

    private static string BuildCard(IReadOnlyList<string> lines)
    {
        // vCardLib resolves fields with StartsWith, so an N line must precede
        // NOTE or NICKNAME and a missing N must be supplied explicitly.
        var version = lines.FirstOrDefault(line => IsProperty(line, "VERSION")) ?? "VERSION:3.0";
        var name = lines.FirstOrDefault(line => IsProperty(line, "N")) ?? "N:;;;;";

        var builder = new StringBuilder();
        builder.Append("BEGIN:VCARD\r\n");
        builder.Append(version).Append("\r\n");
        builder.Append(name).Append("\r\n");
        foreach (var line in lines)
        {
            if (IsProperty(line, "BEGIN") || IsProperty(line, "END") ||
                IsProperty(line, "VERSION") || IsProperty(line, "N"))
            {
                continue;
            }

            builder.Append(line).Append("\r\n");
        }

        builder.Append("END:VCARD\r\n");
        return builder.ToString();
    }

    private static int FindUnquotedSeparator(string text, char separator, int start = 0)
    {
        var quoted = false;
        for (var index = start; index < text.Length; index++)
        {
            if (text[index] == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && text[index] == separator)
            {
                return index;
            }
        }

        return -1;
    }

    private static IEnumerable<string> SplitParameters(string parameters)
    {
        var start = 0;
        while (start < parameters.Length)
        {
            var end = FindUnquotedSeparator(parameters, ';', start);
            if (end < 0)
            {
                yield return parameters[start..];
                yield break;
            }

            yield return parameters[start..end];
            start = end + 1;
        }
    }

    private static bool IsProperty(string line, string name)
    {
        var colon = FindUnquotedSeparator(line, ':');
        if (colon <= 0)
        {
            return false;
        }

        var head = line[..colon];
        var parameterSeparator = head.IndexOf(';');
        var propertyName = parameterSeparator >= 0 ? head[..parameterSeparator] : head;
        return propertyName.Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNormalizeProperty(string line, out string normalized)
    {
        normalized = line;
        var colon = FindUnquotedSeparator(line, ':');
        if (colon <= 0)
        {
            return false;
        }

        var head = line[..colon];
        var value = line[(colon + 1)..];
        var name = head;
        var parameters = string.Empty;
        var parameterSeparator = head.IndexOf(';');
        if (parameterSeparator >= 0)
        {
            name = head[..parameterSeparator];
            parameters = head[(parameterSeparator + 1)..];
        }

        name = name[(name.LastIndexOf('.') + 1)..].ToUpperInvariant();
        if (name.Length == 0)
        {
            return false;
        }

        // vCardLib splits at the first colon. Omit parameters whose quoted values
        // contain colons so it can deserialize the property value.
        if (parameters.Contains(':'))
        {
            parameters = string.Join(";", SplitParameters(parameters).Where(parameter => !parameter.Contains(':')));
        }

        if (IsQuotedPrintable(parameters))
        {
            value = EscapeNewlines(DecodeQuotedPrintable(parameters, value));
            parameters = RemoveParameters(parameters, "ENCODING", "CHARSET");
        }

        if (name == "TEL" && value.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = value[4..].Split(';');
            var extension = parts.Skip(1).FirstOrDefault(part =>
                part.Length > 4 && part.StartsWith("ext=", StringComparison.OrdinalIgnoreCase));
            if (extension is not null)
            {
                value = $"{parts[0]} ext. {extension[4..]}";
                parameters = RemoveParameters(parameters, "VALUE=");
            }
        }

        normalized = parameters.Length == 0
            ? name + ":" + value
            : name + ";" + parameters + ":" + value;
        return true;
    }

    private static string RemoveParameters(string parameters, params string[] names) =>
        string.Join(
            ";",
            parameters
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(parameter => !names.Any(name => parameter.StartsWith(name, StringComparison.OrdinalIgnoreCase))));

    private static string EscapeNewlines(string value) =>
        value.Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");

    private static string EncodeFormattedName(string value) =>
        EscapeNewlines(value.Replace("\\", "\\\\").Replace(",", "\\,").Replace(";", "\\;"));

    private static string DecodeFormattedName(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var decoded = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '\\' && index + 1 < value.Length && value[index + 1] is '\\' or ',' or ';' or 'n' or 'N')
            {
                character = value[++index];
                decoded.Append(character is 'n' or 'N' ? '\n' : character);
            }
            else
            {
                decoded.Append(character);
            }
        }

        return Clean(decoded.ToString());
    }

    private static IReadOnlyList<vCard> ParseCard(string text)
    {
        try
        {
            return vCardDeserializer.FromContent(text).ToList();
        }
        catch (Exception)
        {
            // vCardLib rejects cards the legacy importer must skip instead of failing the file.
            return [];
        }
    }

    private static BorrowerDocument Map(vCard card, string company)
    {
        var contact = new BorrowerDocument
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = FormatName(card.Name),
            DisplayName = DecodeFormattedName(card.FormattedName),
            Comments = Clean(card.Note),
            WebPage = Clean(card.Url?.Value),
            Position = Clean(card.Title),
            Company = company,
            VCardName = card.Name is { } name ? new BorrowerVCardName
            {
                FamilyName = Clean(name.FamilyName),
                GivenName = Clean(name.GivenName),
                AdditionalNames = Clean(name.AdditionalNames),
                HonorificPrefix = Clean(name.HonorificPrefix),
                HonorificSuffix = Clean(name.HonorificSuffix)
            } : null,
            VCardOrganization = card.Organization is { } organization ? new BorrowerVCardOrganization
            {
                Name = Clean(organization.Name),
                PrimaryUnit = Clean(organization.PrimaryUnit),
                SecondaryUnit = Clean(organization.SecondaryUnit)
            } : null
        };

        foreach (var phone in card.PhoneNumbers)
        {
            var number = Clean(phone.Number);
            if (number.Length == 0)
            {
                continue;
            }

            if (phone.Type.HasFlag(TelephoneNumberType.Fax))
            {
                contact.Fax = AppendText(contact.Fax, number);
            }
            else
            {
                contact.Phone = AppendText(contact.Phone, number);
            }
        }

        foreach (var email in card.EmailAddresses)
        {
            contact.Email = AppendText(contact.Email, Clean(email.Value));
        }

        foreach (var address in card.Addresses)
        {
            contact.Address = AppendText(contact.Address, FormatAddress(address));
            contact.VCardAddresses.Add(new BorrowerVCardAddress
            {
                PostOfficeBox = Clean(address.PostOfficeBox),
                ApartmentOrSuiteNumber = Clean(address.ApartmentOrSuiteNumber),
                StreetAddress = Clean(address.StreetAddress),
                CityOrLocality = Clean(address.CityOrLocality),
                StateOrProvinceOrRegion = Clean(address.StateOrProvinceOrRegion),
                PostalOrZipCode = Clean(address.PostalOrZipCode),
                Country = Clean(address.Country),
                Type = (int)address.Type
            });
        }

        foreach (var field in card.CustomFields)
        {
            var key = field.Key.Split(';', ':')[0].Trim();
            if (!IsMessengerKey(key))
            {
                continue;
            }

            var raw = field.Key + ":" + field.Value;
            var separator = raw.IndexOf(':');
            if (separator >= 0 && separator < raw.Length - 1)
            {
                contact.Messenger = AppendText(contact.Messenger, Clean(raw[(separator + 1)..]));
            }
        }

        return contact;
    }

    private static vCard ToCard(BorrowerDocument contact)
    {
        var card = new vCard(vCardVersion.v3)
        {
            FormattedName = NullIfEmpty(EncodeFormattedName(FirstNonEmpty(contact.DisplayName, contact.Name))),
            Name = contact.VCardName is { } structuredName && HasStructuredName(structuredName)
                ? new Name(structuredName.FamilyName, structuredName.GivenName, structuredName.AdditionalNames,
                    structuredName.HonorificPrefix, structuredName.HonorificSuffix)
                : new Name(contact.Name, null, null, null, null),
            Note = NullIfEmpty(contact.Comments),
            Title = NullIfEmpty(contact.Position),
            Url = string.IsNullOrWhiteSpace(contact.WebPage) ? null : new Url(EscapeNewlines(contact.WebPage)),
            Organization = contact.VCardOrganization is { } structuredOrganization
                ? new Organization(structuredOrganization.Name, structuredOrganization.PrimaryUnit,
                    structuredOrganization.SecondaryUnit)
                : string.IsNullOrWhiteSpace(contact.Company)
                    ? null
                    : new Organization(contact.Company, null, null)
        };

        if (contact.ContactMethods is { } methods)
        {
            foreach (var method in methods)
            {
                var value = EscapeNewlines(method.Value);
                switch (method.Kind)
                {
                    case BorrowerContactMethod.Phone:
                        card.PhoneNumbers.Add(new TelephoneNumber(value, TelephoneNumberType.Voice));
                        break;
                    case BorrowerContactMethod.Fax:
                        card.PhoneNumbers.Add(new TelephoneNumber(value, TelephoneNumberType.Fax));
                        break;
                    case BorrowerContactMethod.Email:
                        card.EmailAddresses.Add(new EmailAddress(value));
                        break;
                }
            }

            var payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(methods));
            card.CustomFields.Add(new KeyValuePair<string, string>(ContactMethodsProperty, payload));
        }
        else
        {
            foreach (var number in contact.Phone.Split(", ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                card.PhoneNumbers.Add(new TelephoneNumber(number, TelephoneNumberType.Voice));
            }

            foreach (var number in contact.Fax.Split(", ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                card.PhoneNumbers.Add(new TelephoneNumber(number, TelephoneNumberType.Fax));
            }

            foreach (var email in GetEmailValues(contact.Email))
            {
                card.EmailAddresses.Add(new EmailAddress(email));
            }
        }

        if (contact.VCardAddresses.Count > 0)
        {
            foreach (var address in contact.VCardAddresses)
            {
                card.Addresses.Add(new Address(address.PostOfficeBox, address.ApartmentOrSuiteNumber,
                    address.StreetAddress, address.CityOrLocality, address.StateOrProvinceOrRegion,
                    address.PostalOrZipCode, address.Country, (AddressType)address.Type));
            }
        }
        else if (!string.IsNullOrWhiteSpace(contact.Address))
        {
            card.Addresses.Add(new Address(string.Empty, string.Empty, contact.Address, string.Empty, string.Empty, string.Empty, string.Empty));
        }

        if (!string.IsNullOrWhiteSpace(contact.Messenger))
        {
            card.CustomFields.Add(new KeyValuePair<string, string>("IMPP", EscapeNewlines(contact.Messenger)));
        }

        return card;
    }

    private static void RestoreContactMethods(BorrowerDocument contact, IReadOnlyList<string> lines)
    {
        var property = lines.FirstOrDefault(line => IsProperty(line, ContactMethodsProperty));
        if (property is null)
        {
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(property[(FindUnquotedSeparator(property, ':') + 1)..]);
            if (JsonSerializer.Deserialize<List<BorrowerContactMethod>>(bytes) is { } methods)
            {
                contact.SetContactMethods(methods);
            }
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            // The standard vCard fields remain usable if the extension is malformed.
        }
    }

    private static IEnumerable<string> GetEmailValues(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        if (value.Contains(','))
        {
            var addresses = new MailAddressCollection();
            try
            {
                addresses.Add(value);
                if (addresses.Count > 1)
                {
                    return addresses.Select(static address => address.Address);
                }
            }
            catch (FormatException)
            {
                // Keep free-form values from existing contacts.
            }
        }

        return [value];
    }

    private static string FormatName(Name? name)
    {
        if (name is not { } value)
        {
            return string.Empty;
        }

        return Join([value.HonorificPrefix, value.GivenName, value.AdditionalNames, value.FamilyName, value.HonorificSuffix], " ");
    }

    private static bool HasStructuredName(BorrowerVCardName name) =>
        !string.IsNullOrWhiteSpace(name.FamilyName) ||
        !string.IsNullOrWhiteSpace(name.GivenName) ||
        !string.IsNullOrWhiteSpace(name.AdditionalNames) ||
        !string.IsNullOrWhiteSpace(name.HonorificPrefix) ||
        !string.IsNullOrWhiteSpace(name.HonorificSuffix);

    private static string FormatAddress(Address address) =>
        Join(
            [
                address.PostOfficeBox,
                address.ApartmentOrSuiteNumber,
                address.StreetAddress,
                address.CityOrLocality,
                address.StateOrProvinceOrRegion,
                address.PostalOrZipCode,
                address.Country
            ],
            ", ");

    private static string FormatOrganization(string? line)
    {
        if (line is null)
        {
            return string.Empty;
        }

        var value = line[(line.IndexOf(':') + 1)..];
        var components = new List<string>();
        var start = 0;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '\\')
            {
                index++;
            }
            else if (value[index] == ';')
            {
                components.Add(DecodeFormattedName(value[start..index]));
                start = index + 1;
            }
        }

        components.Add(DecodeFormattedName(value[start..]));
        return Join(components, ", ");
    }

    private static string Join(IEnumerable<string?> parts, string separator) =>
        string.Join(
            separator,
            parts.Select(part => part?.Trim() ?? string.Empty).Where(part => part.Length > 0));

    private static bool IsMessengerKey(string key) =>
        key.Equals("IMPP", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("X-MESSENGER", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("X-SKYPE", StringComparison.OrdinalIgnoreCase);

    private static void Normalize(BorrowerDocument contact)
    {
        contact.Name = contact.Name.Trim();
        contact.DisplayName = contact.DisplayName.Trim();
        contact.Comments = contact.Comments.Trim();
        contact.Phone = contact.Phone.Trim();
        contact.Fax = contact.Fax.Trim();
        contact.Email = contact.Email.Trim();
        contact.WebPage = contact.WebPage.Trim();
        contact.Messenger = contact.Messenger.Trim();
        contact.Address = contact.Address.Trim();
        contact.Company = contact.Company.Trim();
        contact.Position = contact.Position.Trim();

        if (contact.Name.Length == 0)
        {
            contact.Name = contact.DisplayName;
        }

        if (contact.DisplayName.Length == 0)
        {
            contact.DisplayName = contact.Name;
        }
    }

    private static IEnumerable<string> Unfold(string text)
    {
        var rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var lines = new List<string>();
        foreach (var rawLine in rawLines)
        {
            if (rawLine.Length == 0)
            {
                continue;
            }

            var isIndented = rawLine[0] is ' ' or '\t';
            if (lines.Count > 0 && lines[^1].EndsWith('=') && IsQuotedPrintable(lines[^1]))
            {
                lines[^1] = lines[^1][..^1] + (isIndented ? rawLine[1..] : rawLine);
                continue;
            }

            if (lines.Count > 0 && isIndented)
            {
                lines[^1] += rawLine[1..];
                continue;
            }

            lines.Add(rawLine);
        }

        return lines;
    }

    private static bool IsQuotedPrintable(string parameters) =>
        parameters.Contains("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase);

    private static string DecodeQuotedPrintable(string parameters, string value)
    {
        var encoding = ResolveQuotedPrintableEncoding(parameters);
        var bytes = new List<byte>(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            if (character == '=' && i + 2 < value.Length &&
                Uri.IsHexDigit(value[i + 1]) && Uri.IsHexDigit(value[i + 2]))
            {
                bytes.Add(Convert.ToByte(value.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }

            if (character <= 0xFF)
            {
                bytes.Add((byte)character);
            }
            else
            {
                bytes.AddRange(encoding.GetBytes(character.ToString()));
            }
        }

        return encoding.GetString([.. bytes]);
    }

    private static Encoding ResolveQuotedPrintableEncoding(string parameters)
    {
        foreach (var parameter in parameters.Split(';', StringSplitOptions.TrimEntries))
        {
            var separator = parameter.IndexOf('=');
            if (separator <= 0 ||
                !parameter[..separator].TrimEnd().Equals("CHARSET", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var charset = parameter[(separator + 1)..].Trim().Trim('"');
            if (charset.Equals("LATIN-1", StringComparison.OrdinalIgnoreCase) ||
                charset.Equals("LATIN1", StringComparison.OrdinalIgnoreCase))
            {
                return Encoding.Latin1;
            }

            try
            {
                return LegacyEncoding.Get(charset);
            }
            catch (ArgumentException)
            {
                break;
            }
        }

        return Encoding.UTF8;
    }

    private static string AppendText(string existing, string value)
    {
        if (value.Length == 0)
        {
            return existing;
        }

        return existing.Length == 0 ? value : existing + ", " + value;
    }

    private static string Clean(string? value) =>
        string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    private static string FirstNonEmpty(string first, string second) =>
        !string.IsNullOrWhiteSpace(first) ? first : second;

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
