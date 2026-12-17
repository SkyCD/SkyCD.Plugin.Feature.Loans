using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;
using SkyCD.SDK.Extensions;
using SkyCD.Plugin.Feature.Loans.Exceptions;
using SkyCD.Plugin.Feature.Loans.Import;
using SkyCD.Plugin.Feature.Loans.Parsing;

namespace SkyCD.Plugin.Feature.Loans.Models;

public sealed class CatalogLoanService
{
    internal const string HistoryProperty = "loan_history";
    private readonly ICatalogService catalog;
    private readonly LoanRecordStore<BorrowerDocument> borrowers;
    private readonly object contactsGate = new();

    public CatalogLoanService(ICatalogService catalog, IPluginDatabaseService storage)
    {
        this.catalog = catalog;
        borrowers = new(storage.OpenCollection("borrowers"));
    }

    private LoanDocument[] ReadAllLoans()
    {
        using var repository = catalog.GetCatalogRepository();
        return repository.QueryDocuments().AsEnumerable().SelectMany(ReadHistory).ToArray();
    }

    internal static List<LoanDocument> ReadHistory(CatalogRecord entry)
    {
        if (entry.Properties.GetValueOrDefault(HistoryProperty) is not { } value)
        {
            return [];
        }

        var history = value is JsonElement json ? json : JsonSerializer.SerializeToElement(value);
        if (history.ValueKind != JsonValueKind.Object ||
            !history.TryGetProperty("loans", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var loans = entries.Deserialize<List<LoanDocument>>(JsonSerializerOptions.Web) ?? [];
        if (history.TryGetProperty(LoanHistory.PrivateField, out var field) && field.ValueKind == JsonValueKind.Object)
        {
            var details = field.Deserialize<Dictionary<string, LoanDetails>>(JsonSerializerOptions.Web) ?? [];
            foreach (var loan in loans)
            {
                if (details.TryGetValue(loan.Id, out var detail))
                {
                    loan.Note = detail.Note;
                    loan.BorrowerName = detail.BorrowerName;
                }
            }
        }

        return loans;
    }

    private async Task<List<LoanDocument>> LoadHistoryAsync(string entryId, CancellationToken cancellationToken = default)
    {
        using var repository = catalog.GetCatalogRepository();
        var entry = await repository.GetDocumentAsync(entryId, cancellationToken) ?? throw new LoanEditException();
        return ReadHistory(entry);
    }

    private async Task SaveHistoryAsync(string entryId, List<LoanDocument> history,
        CancellationToken cancellationToken = default)
    {
        var details = history.ToDictionary(loan => loan.Id,
            loan => new LoanDetails(loan.Note, borrowers.Get(loan.BorrowerId)?.Name ?? loan.BorrowerName),
            StringComparer.Ordinal);
        var value = JsonSerializer.SerializeToElement(new LoanHistory(history, details), JsonSerializerOptions.Web);
        using var repository = catalog.GetCatalogRepository();
        var updated = await repository.QueryDocuments().Where(entry => entry.Id == entryId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Properties[HistoryProperty], value),
                cancellationToken);
        if (updated != 1)
        {
            throw new LoanEditException();
        }
    }

    public IReadOnlyList<BorrowerDocument> GetBorrowers() => borrowers.GetAll()
        .Where(contact => !contact.IsArchived)
        .OrderBy(contact => contact.Name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<BorrowerDocument> GetContacts() => GetBorrowers();

    public BorrowerDocument? GetContact(string id) => borrowers.Get(id) is { IsArchived: false } contact ? contact : null;

    internal string GetBorrowerName(LoanDocument loan) =>
        borrowers.Get(loan.BorrowerId)?.Name ?? loan.BorrowerName ?? string.Empty;

    public bool IsContactInUse(string contactId) => ReadAllLoans()
        .Any(loan => string.Equals(loan.BorrowerId, contactId, StringComparison.Ordinal));

    public string GetEntryName(string entryId)
    {
        using var repository = catalog.GetCatalogRepository();
        return repository.QueryDocuments().Where(entry => entry.Id == entryId).Take(1).Select(entry => entry.Name)
            .AsEnumerable().FirstOrDefault() ?? entryId;
    }

    public IReadOnlyList<LoanDocument> GetActiveLoansForContact(string contactId) => ReadAllLoans()
        .Where(loan => loan.IsActive && string.Equals(loan.BorrowerId, contactId, StringComparison.Ordinal))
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
        lock (contactsGate)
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
        }
    }

    internal void SaveContact(BorrowerDocument contact)
    {
        lock (contactsGate)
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
        }
    }

    internal void DeleteContact(string id)
    {
        lock (contactsGate)
        {
            if (string.IsNullOrWhiteSpace(id) || GetContact(id) is not { } contact || IsContactInUse(id))
            {
                throw new ContactEditException();
            }

            // Catalogs on disk may still contain this ID. Keep the name so old history remains readable.
            borrowers.Save(id, new BorrowerDocument { Id = id, Name = contact.Name, IsArchived = true });
        }
    }

    internal ContactImportResult ImportContacts(IReadOnlyList<BorrowerDocument> contacted)
    {
        var added = 0;
        var updated = 0;
        lock (contactsGate)
        {
            var existing = GetBorrowers().ToList();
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
        }
        return new ContactImportResult(added, updated);
    }

    internal string ExportContacts() => VCardCodec.Write(GetBorrowers());

    public IReadOnlyList<LoanDocument> GetHistory(string entryId)
    {
        using var repository = catalog.GetCatalogRepository();
        return repository.QueryDocuments()
            .Where(entry => entry.Id == entryId).Take(1).AsEnumerable()
            .SelectMany(ReadHistory)
            .OrderByDescending(loan => loan.IsActive)
            .ThenByDescending(loan => loan.LoanDate, StringComparer.Ordinal)
            .ThenBy(loan => loan.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyDictionary<string, (string Borrower, bool Overdue)> GetActiveLoans(DateOnly today)
    {
        var names = borrowers.GetAll().ToDictionary(contact => contact.Id, contact => contact.Name, StringComparer.Ordinal);
        return ReadAllLoans().Where(loan => loan.IsActive)
            .GroupBy(loan => loan.EntryId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group =>
            {
                var active = group.OrderByDescending(loan => loan.LoanDate, StringComparer.Ordinal)
                    .ThenBy(loan => loan.Id, StringComparer.Ordinal).First();
                return (names.GetValueOrDefault(active.BorrowerId, active.BorrowerName ?? string.Empty), group.Any(loan => loan.IsOverdue(today)));
            }, StringComparer.Ordinal);
    }

    internal async Task LendAsync(string entryId, string borrowerId, DateOnly date, DateOnly? due, string? note)
    {
        var history = await LoadHistoryAsync(entryId);
        if (GetContact(borrowerId) is null || due < date || history.Any(loan => loan.IsActive))
        {
            throw new LoanEditException();
        }

        history.Add(new LoanDocument
        {
            Id = Guid.NewGuid().ToString("N"),
            EntryId = entryId,
            BorrowerId = borrowerId,
            LoanDate = FormatDate(date),
            DueDate = due is { } dueDate ? FormatDate(dueDate) : null,
            Note = note?.Trim()
        });
        await SaveHistoryAsync(entryId, history);
    }

    internal async Task EditAsync(string entryId, string loanId, string borrowerId, DateOnly date, DateOnly? due, string? note)
    {
        var history = await LoadHistoryAsync(entryId);
        var loan = FindActiveLoan(history, loanId);
        if (GetContact(borrowerId) is null || due < date)
        {
            throw new LoanEditException();
        }

        history[history.IndexOf(loan)] = new LoanDocument
        {
            Id = loan.Id,
            EntryId = entryId,
            BorrowerId = borrowerId,
            LoanDate = FormatDate(date),
            DueDate = due is { } dueDate ? FormatDate(dueDate) : null,
            Note = note?.Trim(),
            SourceId = loan.SourceId
        };
        await SaveHistoryAsync(entryId, history);
    }

    internal async Task ReturnAsync(string entryId, string loanId, DateOnly date)
    {
        var history = await LoadHistoryAsync(entryId);
        var loan = FindActiveLoan(history, loanId);
        if (LoanDocument.TryReadDate(loan.LoanDate, out var lent) && date < lent)
        {
            throw new LoanEditException();
        }

        loan.ReturnDate = FormatDate(date);
        await SaveHistoryAsync(entryId, history);
    }

    private static LoanDocument FindActiveLoan(IEnumerable<LoanDocument> history, string loanId) =>
        history.FirstOrDefault(loan => loan.Id == loanId && loan.IsActive) ?? throw new LoanEditException();

    internal async Task AddImportedLoanAsync(LoanDocument loan)
    {
        var history = await LoadHistoryAsync(loan.EntryId);
        if (!history.Any(existing => existing.Id == loan.Id))
        {
            history.Add(loan);
            await SaveHistoryAsync(loan.EntryId, history);
        }
    }

    internal BorrowerDocument FindOrCreateBorrower(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw new LoanEditException();
        }

        lock (contactsGate)
        {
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
        if (source.ContactMethods is not null || target.ContactMethods is not null)
        {
            var incoming = source.GetContactMethods().ToArray();
            var kinds = incoming.Select(method => method.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
            target.SetContactMethods(target.GetContactMethods()
                .Where(method => !kinds.Contains(method.Kind)).Concat(incoming));
        }
        else
        {
            target.Phone = Prefer(source.Phone, target.Phone);
            target.Fax = Prefer(source.Fax, target.Fax);
            target.Email = Prefer(source.Email, target.Email);
            target.WebPage = Prefer(source.WebPage, target.WebPage);
            target.Messenger = Prefer(source.Messenger, target.Messenger);
        }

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
