using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed class BorrowerDocument : IModel<string>
{
    public string Id { get; init; } = string.Empty;

    public bool IsArchived { get; set; }

    public string Name { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Comments { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    public string Fax { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string WebPage { get; set; } = string.Empty;

    public string Messenger { get; set; } = string.Empty;

    // Null identifies documents that still use the original fixed fields.
    public List<BorrowerContactMethod>? ContactMethods { get; set; }

    internal IEnumerable<BorrowerContactMethod> GetContactMethods() => ContactMethods ??
        LegacyMethods().ToList();

    private IEnumerable<BorrowerContactMethod> LegacyMethods()
    {
        foreach (var (kind, value) in new (string, string)[]
        {
            (BorrowerContactMethod.Phone, Phone), (BorrowerContactMethod.Fax, Fax),
            (BorrowerContactMethod.Email, Email), (BorrowerContactMethod.Web, WebPage),
            (BorrowerContactMethod.Messenger, Messenger)
        })
        {
            var values = kind is BorrowerContactMethod.Phone or BorrowerContactMethod.Fax or BorrowerContactMethod.Email
                ? value.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [value];
            foreach (var entry in values.Where(entry => !string.IsNullOrWhiteSpace(entry)))
            {
                yield return new BorrowerContactMethod(kind, entry);
            }
        }
    }

    internal void SetContactMethods(IEnumerable<BorrowerContactMethod> methods)
    {
        var entries = methods.Where(method => method is not null &&
                !string.IsNullOrWhiteSpace(method.Kind) && !string.IsNullOrWhiteSpace(method.Value))
            .Select(method => method with { Kind = method.Kind.Trim(), Value = method.Value.Trim() })
            .ToList();

        ContactMethods = entries;
        Phone = LegacyValue(BorrowerContactMethod.Phone);
        Fax = LegacyValue(BorrowerContactMethod.Fax);
        Email = LegacyValue(BorrowerContactMethod.Email);
        WebPage = entries.FirstOrDefault(method => method.Kind == BorrowerContactMethod.Web)?.Value ?? string.Empty;
        Messenger = LegacyValue(BorrowerContactMethod.Messenger);

        string LegacyValue(string kind) => string.Join(", ", entries
            .Where(method => method.Kind == kind).Select(method => method.Value));
    }

    public string Address { get; set; } = string.Empty;

    public string Company { get; set; } = string.Empty;

    public string Position { get; set; } = string.Empty;

    public BorrowerVCardName? VCardName { get; set; }

    public List<BorrowerVCardAddress> VCardAddresses { get; set; } = [];

    public BorrowerVCardOrganization? VCardOrganization { get; set; }
}
