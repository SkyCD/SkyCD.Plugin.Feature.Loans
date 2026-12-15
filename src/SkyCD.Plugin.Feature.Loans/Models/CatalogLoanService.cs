using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Feature.Loans.Exceptions;
using SkyCD.Plugin.Feature.Loans.Import;
using SkyCD.Plugin.Feature.Loans.Parsing;

namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed class CatalogLoanService
{
    private readonly ICatalogService catalog;
    private readonly IPluginDatabaseService storage;
    private readonly LoanRecordStore<BorrowerDocument> borrowers;
    private readonly LoanRecordStore<LoanDocument> loans;

    public CatalogLoanService(ICatalogService catalog, IPluginDatabaseService storage)
    {
        this.catalog = catalog;
        this.storage = storage;
        borrowers = new(storage.OpenCollection("borrowers"));
        loans = new(storage.OpenCollection("loans"));
    }

    public string CatalogPath { get; set; } = string.Empty;

    private static StringComparison CatalogPathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private bool IsInCatalog(LoanDocument loan) =>
        string.Equals(loan.CatalogPath, CatalogPath, CatalogPathComparison);

    internal void SaveUnderPath(string destination)
    {
        if (string.Equals(CatalogPath, destination, CatalogPathComparison))
        {
            return;
        }

        storage.RunInBatch(() =>
        {
            var records = loans.GetAll();
            var firstSave = string.IsNullOrEmpty(CatalogPath);
            foreach (var loan in records.Where(IsInCatalog))
            {
                if (firstSave)
                {
                    loan.CatalogPath = destination;
                    Save(loan);
                    continue;
                }

                var targetKey = System.Text.Json.JsonSerializer.Serialize(new[]
                {
                    loan.Id, OperatingSystem.IsWindows() ? destination.ToUpperInvariant() : destination
                });
                var id = "copy-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(targetKey)));
                Save(new LoanDocument
                {
                    Id = id,
                    CatalogPath = destination,
                    EntryId = loan.EntryId,
                    BorrowerId = loan.BorrowerId,
                    LoanDate = loan.LoanDate,
                    DueDate = loan.DueDate,
                    ReturnDate = loan.ReturnDate,
                    Note = loan.Note,
                    SourceId = loan.SourceId
                });
            }
        });
    }

    public IReadOnlyList<BorrowerDocument> GetBorrowers() => borrowers.GetAll()
        .OrderBy(contact => contact.Name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<BorrowerDocument> GetContacts() => GetBorrowers();

    public BorrowerDocument? GetContact(string id) => borrowers.Get(id);

    public bool IsContactInUse(string contactId) => loans.GetAll()
        .Any(loan => string.Equals(loan.BorrowerId, contactId, StringComparison.Ordinal));

    public string GetEntryName(string entryId) => catalog.QueryDocuments().Where(entry => entry.Id == entryId).Take(1).Select(entry => entry.Name).AsEnumerable().FirstOrDefault() ?? entryId;

    public IReadOnlyList<LoanDocument> GetActiveLoansForContact(string contactId) => loans.GetAll()
        .Where(loan => loan.IsActive && string.Equals(loan.BorrowerId, contactId, StringComparison.Ordinal) &&
            IsInCatalog(loan))
        .OrderBy(loan => loan.DueDate ?? "9999-99-99", StringComparer.Ordinal)
        .ThenBy(loan => loan.Id, StringComparer.Ordinal)
        .ToArray();

    internal BorrowerDocument CreateContact(string name)
    {
        var contact = new BorrowerDocument { Id = Guid.NewGuid().ToString("N"), Name = name };
        CreateContact(contact);
        return contact;
    }

    internal void CreateContact(BorrowerDocument contact)
    {
        storage.RunInBatch(() =>
        {
            var name = contact.Name.Trim();
            if (string.IsNullOrWhiteSpace(contact.Id) || name.Length == 0 || borrowers.Get(contact.Id) is not null ||
                GetBorrowers().Any(other => string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ContactEditException();
            }

            contact.Name = name;
            TrimFields(contact);
            borrowers.Save(contact.Id, contact);
        });
    }

    internal void SaveContact(BorrowerDocument contact)
    {
        storage.RunInBatch(() =>
        {
            var name = contact.Name.Trim();
            if (string.IsNullOrWhiteSpace(contact.Id) || name.Length == 0 || borrowers.Get(contact.Id) is null ||
                GetBorrowers().Any(other =>
                    other.Id != contact.Id && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ContactEditException();
            }

            contact.Name = name;
            TrimFields(contact);
            borrowers.Save(contact.Id, contact);
        });
    }

    internal void DeleteContact(string id)
    {
        storage.RunInBatch(() =>
        {
            if (string.IsNullOrWhiteSpace(id) || borrowers.Get(id) is null || IsContactInUse(id))
            {
                throw new ContactEditException();
            }

            borrowers.Delete(id);
        });
    }

    internal ContactImportResult ImportContacts(IReadOnlyList<BorrowerDocument> contacted)
    {
        var added = 0;
        var updated = 0;
        var existing = GetBorrowers().ToList();
        storage.RunInBatch(() =>
        {
            foreach (var contact in contacted)
            {
                var name = contact.Name.Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                contact.Name = name;
                TrimFields(contact);
                var match = FindContact(existing, contact);
                if (match is null)
                {
                    borrowers.Save(contact.Id, contact);
                    existing.Add(contact);
                    added++;
                    continue;
                }

                MergeContact(match, contact);
                borrowers.Save(match.Id, match);
                updated++;
            }
        });
        return new ContactImportResult(added, updated);
    }

    internal string ExportContacts() => VCardCodec.Write(GetBorrowers());

    public IReadOnlyList<LoanDocument> GetHistory(string entryId) => loans.GetAll()
        .Where(loan => loan.EntryId == entryId && IsInCatalog(loan))
        .OrderByDescending(loan => loan.IsActive)
        .ThenByDescending(loan => loan.LoanDate, StringComparer.Ordinal)
        .ThenBy(loan => loan.Id, StringComparer.Ordinal)
        .ToArray();

    public IReadOnlyDictionary<string, (string Borrower, bool Overdue)> GetActiveLoans(DateOnly today)
    {
        var names = GetBorrowers().ToDictionary(contact => contact.Id, contact => contact.Name, StringComparer.Ordinal);
        return loans.GetAll().Where(loan => loan.IsActive && IsInCatalog(loan))
            .GroupBy(loan => loan.EntryId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group =>
            {
                var active = group.OrderByDescending(loan => loan.LoanDate, StringComparer.Ordinal)
                    .ThenBy(loan => loan.Id, StringComparer.Ordinal).First();
                return (names.GetValueOrDefault(active.BorrowerId, string.Empty), group.Any(loan => loan.IsOverdue(today)));
            }, StringComparer.Ordinal);
    }

    internal void Lend(string entryId, string borrowerId, DateOnly date, DateOnly? due, string? note)
    {
        storage.RunInBatch(() =>
        {
            if (!catalog.QueryDocuments().Any(entry => entry.Id == entryId) || borrowers.Get(borrowerId) is null ||
                due < date || GetHistory(entryId).Any(loan => loan.IsActive))
            {
                throw new LoanEditException();
            }

            Save(new LoanDocument
            {
                Id = Guid.NewGuid().ToString("N"),
                CatalogPath = CatalogPath,
                EntryId = entryId,
                BorrowerId = borrowerId,
                LoanDate = FormatDate(date),
                DueDate = due is { } dueDate ? FormatDate(dueDate) : null,
                Note = note?.Trim()
            });
        });
    }

    internal void Edit(string entryId, string loanId, string borrowerId, DateOnly date, DateOnly? due, string? note)
    {
        storage.RunInBatch(() =>
        {
            var loan = GetEditableLoan(entryId, loanId);
            if (borrowers.Get(borrowerId) is null || due < date)
            {
                throw new LoanEditException();
            }

            Save(new LoanDocument
            {
                Id = loan.Id,
                CatalogPath = loan.CatalogPath,
                EntryId = loan.EntryId,
                BorrowerId = borrowerId,
                LoanDate = FormatDate(date),
                DueDate = due is { } dueDate ? FormatDate(dueDate) : null,
                Note = note?.Trim(),
                SourceId = loan.SourceId
            });
        });
    }

    internal void Return(string entryId, string loanId, DateOnly date) =>
        Return([(entryId, loanId)], date);

    internal void Return(IReadOnlyList<LoanDocument> selection, DateOnly date) =>
        Return(selection.Select(loan => (loan.EntryId, loan.Id)).ToArray(), date);

    private void Return(IReadOnlyList<(string EntryId, string LoanId)> selection, DateOnly date)
    {
        storage.RunInBatch(() =>
        {
            var active = selection.Select(loan => GetEditableLoan(loan.EntryId, loan.LoanId)).ToArray();
            if (active.Any(loan => LoanDocument.TryReadDate(loan.LoanDate, out var lent) && date < lent))
            {
                throw new LoanEditException();
            }

            foreach (var loan in active)
            {
                loan.ReturnDate = FormatDate(date);
                Save(loan);
            }
        });
    }

    private LoanDocument GetEditableLoan(string entryId, string loanId) =>
        loans.Get(loanId) is { IsActive: true } loan && loan.EntryId == entryId && IsInCatalog(loan)
            ? loan
            : throw new LoanEditException();

    internal void Save(LoanDocument loan) => loans.Save(loan.Id, loan);

    internal BorrowerDocument FindOrCreateBorrower(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw new LoanEditException();
        }

        var existing = GetBorrowers().FirstOrDefault(contact =>
            string.Equals(contact.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var contact = new BorrowerDocument { Id = Guid.NewGuid().ToString("N"), Name = trimmed };
        borrowers.Save(contact.Id, contact);
        return contact;
    }

    private static string FormatDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static BorrowerDocument? FindContact(IReadOnlyList<BorrowerDocument> contacts, BorrowerDocument incoming)
    {
        if (!string.IsNullOrWhiteSpace(incoming.Email))
        {
            var byEmail = contacts.FirstOrDefault(contact =>
                string.Equals(contact.Email, incoming.Email, StringComparison.OrdinalIgnoreCase));
            if (byEmail is not null)
            {
                return byEmail;
            }
        }

        var byName = contacts.Where(contact =>
            string.Equals(contact.Name, incoming.Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return byName.Length == 1 &&
               (string.IsNullOrWhiteSpace(incoming.Email) || string.IsNullOrWhiteSpace(byName[0].Email))
            ? byName[0]
            : null;
    }

    private static void MergeContact(BorrowerDocument target, BorrowerDocument source)
    {
        target.DisplayName = Prefer(source.DisplayName, target.DisplayName);
        target.Comments = Prefer(source.Comments, target.Comments);
        target.Phone = Prefer(source.Phone, target.Phone);
        target.Fax = Prefer(source.Fax, target.Fax);
        target.Email = Prefer(source.Email, target.Email);
        target.WebPage = Prefer(source.WebPage, target.WebPage);
        target.Messenger = Prefer(source.Messenger, target.Messenger);
        target.Address = Prefer(source.Address, target.Address);
        target.Company = Prefer(source.Company, target.Company);
        target.Position = Prefer(source.Position, target.Position);
    }

    private static string Prefer(string incoming, string existing) => incoming.Length > 0 ? incoming : existing;

    private static void TrimFields(BorrowerDocument contact)
    {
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
    }
}
