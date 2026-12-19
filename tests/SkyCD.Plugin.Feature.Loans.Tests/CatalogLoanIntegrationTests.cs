using System;
using SkyCD.SDK.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans.Exceptions;
using SkyCD.Plugin.Feature.Loans.Import;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Parsing;
using SkyCD.Plugin.Feature.Loans.Views;
using SkyCD.Presentation.Staging;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.TestSupport;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Plugin.Feature.Loans.Tests;

public sealed class CatalogLoanIntegrationTests
{
    [Fact]
    public async Task SourceFixturesPreserveDatePrecisionHistoryAndProvenanceAcrossReopen()
    {
        var entries = new[]
        {
            Document("gcstar", "The Matrix",
                ("Borrower", "Alice"),
                ("LendDate", "2024-03-01"),
                ("Borrowings", "Alice | 2024-03-01 |  | Bob | 2023-01-05 | 2023-01-20 |")),
            Document("tellico", "Tellico item",
                ("Borrower", "Alice"),
                ("LoanDate", "2024-01-05"),
                ("DueDate", "2024-02-05"),
                ("LoanUid", "u1")),
            Document("unmapped", "Undated item",
                ("DueDate", "invalid"),
                ("LoanUid", "orphan"))
        };
        var records = entries.Select(entry => new CatalogItem(entry.Id, entry.Name, CatalogItemKind.File)
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(entry.Properties)
        }).ToArray();
        using var workspace = new TestWorkspace();
        using (var database = OpenDatabase(workspace.Root))
        {
            var catalog = OpenCatalog(database);
            foreach (var entry in entries)
            {
                catalog.Save(entry.Id, entry);
            }

            var service = LoansTestHost.OpenService(catalog);
            var mapper = new ImportedLoanMapper(service);
            var warning = Assert.Single(await mapper.ImportAsync(records));
            Assert.Contains("DueDate", warning);
            Assert.Contains("LoanUid", warning);
            await mapper.ImportAsync(records);
            Assert.Equal(2, service.GetHistory("gcstar").Count);
            Assert.Single(service.GetHistory("tellico"));

            var editor = new LoanDialogViewModel(service, "tellico", () => { });
            await editor.MarkReturnedCommand.ExecuteAsync(null);
            Assert.Empty(editor.Error);
            await mapper.ImportAsync(records);
        }

        using var reopened = OpenDatabase(workspace.Root);
        var repository = OpenCatalog(reopened);
        var lending = LoansTestHost.OpenService(repository);
        var gcstar = lending.GetHistory("gcstar");
        Assert.Contains(gcstar, loan => loan.IsActive && loan.LoanDate == "2024-03-01");
        Assert.Contains(gcstar, loan => !loan.IsActive && loan.ReturnDate == "2023-01-20");
        var tellico = Assert.Single(lending.GetHistory("tellico"));
        Assert.Equal("2024-01-05", tellico.LoanDate);
        Assert.Equal("2024-02-05", tellico.DueDate);
        Assert.Equal("u1", tellico.SourceId);
        Assert.False(tellico.IsActive);
        Assert.Equal("u1", repository.Get("tellico")!.Properties["LoanUid"]);
        Assert.Equal(2, lending.GetBorrowers().Count);
        Assert.Empty(lending.GetHistory("unmapped"));
    }

    [Fact]
    public async Task ReturnCommandRequiresAnActiveLoanAndHistoryEmptinessIsExposed()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var catalog = OpenCatalog(database);
        catalog.Save("book", new CatalogDocument { Id = "book", Name = "Book" });
        var service = LoansTestHost.OpenService(catalog);
        var contacts = new ContactsDialogViewModel(service);
        contacts.AddContactCommand.Execute(null);
        contacts.ContactName = "Alice";
        contacts.SaveContactCommand.Execute(null);
        Assert.Empty(contacts.Error);

        var editor = new LoanDialogViewModel(service, "book", () => { });
        Assert.True(editor.IsEmptyHistoryVisible);
        Assert.False(editor.HasHistory);
        Assert.False(editor.MarkReturnedCommand.CanExecute(null));

        editor.SelectedBorrower = Assert.Single(editor.Borrowers);
        await editor.MarkLentCommand.ExecuteAsync(null);
        Assert.Empty(editor.Error);
        Assert.False(editor.IsEmptyHistoryVisible);
        Assert.True(editor.HasHistory);
        Assert.True(editor.MarkReturnedCommand.CanExecute(null));

        await editor.MarkReturnedCommand.ExecuteAsync(null);
        Assert.Empty(editor.Error);
        Assert.False(editor.MarkReturnedCommand.CanExecute(null));
        Assert.True(editor.HasHistory);
        Assert.False(editor.IsEmptyHistoryVisible);
    }

    [Fact]
    public async Task SyncRemapsScannedIdsAndPreservesLoansAndRenamedBorrowerReferences()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var catalog = OpenCatalog(database);
        var original = new CatalogDocument { Id = "existing", Name = "Disk" };
        catalog.Save(original.Id, original);
        var service = LoansTestHost.OpenService(catalog);
        var contacts = new ContactsDialogViewModel(service);
        var editor = new LoanDialogViewModel(service, original.Id, () => { }, () =>
        {
            contacts.AddContactCommand.Execute(null);
            contacts.ContactName = "Alice";
            contacts.SaveContactCommand.Execute(null);
            return Task.CompletedTask;
        })
        {
            LoanDate = "2024-04-01",
            DueDate = "2024-04-02",
            Note = "Box included"
        };
        Assert.Empty(editor.Borrowers);
        await editor.ManageBorrowersCommand.ExecuteAsync(null);
        Assert.Empty(contacts.Error);
        var borrower = Assert.Single(editor.Borrowers);
        Assert.Equal("Alice", borrower.Name);
        editor.SelectedBorrower = borrower;
        await editor.MarkLentCommand.ExecuteAsync(null);
        Assert.Empty(editor.Error);
        contacts.ContactName = "Alex";
        contacts.SaveContactCommand.Execute(null);
        Assert.Empty(contacts.Error);

        var scan = new CatalogDocument { Id = "scan", Name = original.Name, Size = 100 };
        var merged = Assert.Single(new CatalogEntryMerger().Merge([scan], [catalog.Get(original.Id)!]));
        catalog.Save(merged.Id, merged);
        var active = service.GetActiveLoans(new DateOnly(2024, 4, 3));
        Assert.Equal(("Alex", true), active[merged.Id]);
        var history = Assert.Single(service.GetHistory(merged.Id));
        Assert.Equal(borrower.Id, history.BorrowerId);
        Assert.Equal("Box included", history.Note);
        Assert.False(history.IsOverdue(new DateOnly(2024, 4, 2)));
        Assert.Equal(100, catalog.Get(merged.Id)!.Size);
    }

    [Fact]
    public void ContactsDialogPersistsNewContactsOnlyOnExplicitSave()
    {
        using var workspace = new TestWorkspace();
        string savedId;
        using (var database = OpenDatabase(workspace.Root))
        {
            var service = LoansTestHost.OpenService(OpenCatalog(database));
            var changes = 0;
            var canceled = new ContactsDialogViewModel(service, () => changes++);
            canceled.AddContactCommand.Execute(null);

            Assert.Single(canceled.Contacts);
            Assert.Empty(canceled.StatusText);
            Assert.Empty(service.GetContacts());
            Assert.Equal(0, changes);

            var reopened = new ContactsDialogViewModel(service, () => changes++);
            Assert.Empty(reopened.Contacts);
            reopened.AddContactCommand.Execute(null);
            reopened.DeleteContactCommand.Execute(null);
            Assert.Empty(reopened.Contacts);
            Assert.Empty(service.GetContacts());
            Assert.Equal(0, changes);

            reopened.AddContactCommand.Execute(null);
            reopened.ContactName = " Alice ";
            reopened.ContactMethods.Add(new ContactMethodRowViewModel(
                new BorrowerContactMethod(BorrowerContactMethod.Email, " alice@example.com "), _ => { }));
            reopened.AddContactMethodCommand.Execute(null);
            reopened.ContactMethods[1].Type = "Signal";
            reopened.ContactMethods[1].Value = "@alice";
            reopened.AddContactMethodCommand.Execute(null);
            reopened.ContactMethods[2].Type = "Signal";
            reopened.ContactMethods[2].Value = "@alice.work";
            reopened.SaveContactCommand.Execute(null);

            Assert.Empty(reopened.Error);
            Assert.Equal(1, changes);
            var saved = Assert.Single(service.GetContacts());
            Assert.Equal("Alice", saved.Name);
            Assert.Equal("alice@example.com", saved.Email);
            Assert.Equal(saved.Id, reopened.SelectedContact?.Id);
            savedId = saved.Id;
        }

        using var reopenedDatabase = OpenDatabase(workspace.Root);
        var reopenedService = LoansTestHost.OpenService(OpenCatalog(reopenedDatabase));
        var persisted = Assert.Single(reopenedService.GetContacts());
        Assert.Equal(savedId, persisted.Id);
        Assert.Equal(new[]
        {
            new BorrowerContactMethod(BorrowerContactMethod.Email, "alice@example.com"),
            new BorrowerContactMethod("Signal", "@alice"),
            new BorrowerContactMethod("Signal", "@alice.work")
        }, persisted.ContactMethods);
        Assert.Equal(persisted.ContactMethods, Assert.Single(VCardCodec.Parse(reopenedService.ExportContacts())).ContactMethods);
    }

    [Fact]
    public async Task ContactsPersistLoanLinksAndVCardDetailsAcrossReopen()
    {
        using var workspace = new TestWorkspace();
        string contactId;
        const string itemId = "album";
        using (var database = OpenDatabase(workspace.Root))
        {
            var catalog = OpenCatalog(database);
            catalog.Save(itemId, new CatalogDocument { Id = itemId, Name = "Album" });
            var service = LoansTestHost.OpenService(catalog);
            var contact = service.CreateContact("Alice");
            contactId = contact.Id;
            contact.DisplayName = "Alice Example";
            contact.Email = "alice@example.com";
            contact.Company = "ACME";
            contact.Phone = "+1 555 0100";
            contact.Address = "1 Main St";
            service.SaveContact(contact);
            await service.LendAsync(itemId, contactId, new DateOnly(2024, 5, 1), new DateOnly(2024, 5, 10), "Box");

            var active = Assert.Single(service.GetActiveLoansForContact(contactId));
            Assert.Equal("Album", service.GetEntryName(active.EntryId));
            Assert.Contains("FN:Alice Example", service.ExportContacts(), StringComparison.Ordinal);
            Assert.Throws<ContactEditException>(() => service.DeleteContact(contactId));
        }

        using (var reopened = OpenDatabase(workspace.Root))
        {
            var catalog = OpenCatalog(reopened);
            var service = LoansTestHost.OpenService(catalog);
            var contact = Assert.Single(service.GetContacts());
            Assert.Equal(contactId, contact.Id);
            Assert.Equal("Alice Example", contact.DisplayName);
            Assert.Equal("alice@example.com", contact.Email);
            Assert.Equal("ACME", contact.Company);
            Assert.Equal("+1 555 0100", contact.Phone);
            Assert.Equal("1 Main St", contact.Address);

            var active = Assert.Single(service.GetActiveLoansForContact(contactId));
            Assert.Equal(itemId, active.EntryId);
            Assert.Equal("Album", service.GetEntryName(itemId));
        }
    }

    [Fact]
    public void VCardImportAcceptsCaseInsensitivePropertyNames()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var service = LoansTestHost.OpenService(OpenCatalog(database));

        const string text = "begin:vcard\r\nversion:3.0\r\nn:Doe;Jane;;;\r\nfN:Jane Doe\r\nemail:Jane.Doe@example.com\r\nend:vcard\r\n";

        Assert.Equal(new ContactImportResult(1, 0), service.ImportContacts(VCardCodec.Parse(text)));

        var contact = Assert.Single(service.GetContacts());
        Assert.Equal("Jane Doe", contact.DisplayName);
        Assert.Equal("Jane.Doe@example.com", contact.Email);
    }

    [Fact]
    public void VCardImportMergesByEmailAndUnusedContactsStayDeletable()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var service = LoansTestHost.OpenService(OpenCatalog(database));

        const string original = """
            BEGIN:VCARD
            VERSION:3.0
            FN:Alice
            EMAIL:alice@example.com
            TEL;TYPE=VOICE:+1 555 0100
            END:VCARD
            """;
        const string updated = """
            BEGIN:VCARD
            VERSION:3.0
            FN:Alice Example
            EMAIL:alice@example.com
            TEL;TYPE=VOICE:+1 555 0200
            ORG:ACME
            END:VCARD
            """;

        Assert.Equal(new ContactImportResult(1, 0), service.ImportContacts(VCardCodec.Parse(original)));
        Assert.Equal(new ContactImportResult(0, 1), service.ImportContacts(VCardCodec.Parse(updated)));

        var contact = Assert.Single(service.GetContacts());
        Assert.Equal("Alice Example", contact.DisplayName);
        Assert.Equal("+1 555 0200", contact.Phone);
        Assert.Equal("ACME", contact.Company);
        Assert.Contains("TEL;TYPE=VOICE:+1 555 0200", service.ExportContacts(), StringComparison.OrdinalIgnoreCase);
        Assert.Throws<ContactEditException>(() => service.CreateContact("alice"));

        service.DeleteContact(contact.Id);
        Assert.Empty(service.GetContacts());
    }

    [Fact]
    public async Task VCardImportKeepsSameNameBorrowersWithDifferentEmailsSeparate()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var catalog = OpenCatalog(database);
        catalog.Save("album", Document("album", "Album"));
        var service = LoansTestHost.OpenService(catalog);

        static string Card(string email) => $"""
            BEGIN:VCARD
            VERSION:3.0
            N:Doe;Jane;;;
            FN:Jane Doe
            EMAIL:{email}
            END:VCARD
            """;

        Assert.Equal(new ContactImportResult(1, 0), service.ImportContacts(VCardCodec.Parse(Card("first@example.com"))));
        var first = Assert.Single(service.GetContacts());
        await service.LendAsync("album", first.Id, new DateOnly(2024, 5, 1), new DateOnly(2024, 5, 10), "");

        Assert.Equal(new ContactImportResult(1, 0), service.ImportContacts(VCardCodec.Parse(Card("second@example.com"))));

        var contacts = service.GetContacts();
        Assert.Equal(2, contacts.Count);
        Assert.Equal("first@example.com", Assert.Single(contacts, contact => contact.Id == first.Id).Email);
        Assert.Contains(contacts, contact => contact.Id != first.Id && contact.Email == "second@example.com");
        Assert.Equal("album", Assert.Single(service.GetActiveLoansForContact(first.Id)).EntryId);
    }

    [Fact]
    public async Task LoanHistoryTravelsWithTheItemWithoutTheOriginalContactStore()
    {
        using var sourceWorkspace = new TestWorkspace();
        using var sourceDatabase = OpenDatabase(sourceWorkspace.Root);
        var source = OpenCatalog(sourceDatabase);
        source.Save("disc", Document("disc", "Disc"));
        var service = LoansTestHost.OpenService(source);
        var borrower = service.CreateContact("Alice");
        await service.LendAsync("disc", borrower.Id, new DateOnly(2026, 12, 16), null, "Private note");

        using var destinationWorkspace = new TestWorkspace();
        using var destinationDatabase = OpenDatabase(destinationWorkspace.Root);
        var destination = OpenCatalog(destinationDatabase);
        destination.Save("disc", source.Get("disc")!);

        var destinationService = LoansTestHost.OpenService(destination);
        Assert.Empty(destinationService.GetContacts());
        var loan = Assert.Single(destinationService.GetHistory("disc"));
        Assert.Equal("Alice", destinationService.GetBorrowerName(loan));
        Assert.Equal("Private note", loan.Note);
        Assert.Equal("2026-12-16", loan.LoanDate);
    }

    private static CatalogDocument Document(string id, string name, params (string Key, string Value)[] properties)
    {
        var collection = new PropertiesCollection();
        foreach (var (key, value) in properties)
        {
            collection[key] = value;
        }

        return new CatalogDocument { Id = id, Name = name, Properties = collection };
    }

    private static CblDatabase OpenDatabase(string directory) =>
        new("lending", new DatabaseConfiguration { Directory = directory });

    private static CatalogDocumentRepository OpenCatalog(CblDatabase database)
    {
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        return repository;
    }
}
