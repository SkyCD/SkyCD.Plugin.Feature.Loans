using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Plugin.Feature.Loans.Exceptions;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Parsing;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Views;

/// <summary>
/// Contact manager dialog: keeps the contact list, the editable contact
/// details, and the items currently lent to the selected contact. A new
/// contact stays in this view model until the user saves it.
/// </summary>
public sealed partial class ContactsDialogViewModel : ObservableObject
{
    private readonly CatalogLoanService service;
    private readonly Action? onChanged;
    private readonly Func<string, string, Task<bool>>? confirmDelete;
    private BorrowerDocument? draft;

    public ContactsDialogViewModel(CatalogLoanService service, Action? onChanged = null, Func<string, string, Task<bool>>? confirmDelete = null)
    {
        this.service = service;
        this.onChanged = onChanged;
        this.confirmDelete = confirmDelete;
        Reload();
    }

    public ObservableCollection<ContactListItem> Contacts { get; } = [];

    public ObservableCollection<ContactLentItem> LentItems { get; } = [];

    [ObservableProperty] private ContactListItem? selectedContact;
    [ObservableProperty] private string contactName = string.Empty;
    [ObservableProperty] private string contactDisplayName = string.Empty;
    [ObservableProperty] private string contactComments = string.Empty;
    [ObservableProperty] private string contactPhone = string.Empty;
    [ObservableProperty] private string contactFax = string.Empty;
    [ObservableProperty] private string contactEmail = string.Empty;
    [ObservableProperty] private string contactWebPage = string.Empty;
    [ObservableProperty] private string contactMessenger = string.Empty;
    [ObservableProperty] private string contactAddress = string.Empty;
    [ObservableProperty] private string contactCompany = string.Empty;
    [ObservableProperty] private string contactPosition = string.Empty;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string error = string.Empty;
    [ObservableProperty] private bool hasLentItems;
    [ObservableProperty] private string? contactNameValidationMessage;

    partial void OnContactNameChanged(string value) => ContactNameValidationMessage = null;

    internal void ValidateContactName()
    {
        if (SelectedContact is not { } selected)
        {
            ContactNameValidationMessage = null;
            return;
        }

        var name = ContactName.Trim();
        var localization = LoansKeys.Text;
        ContactNameValidationMessage = name.Length == 0
            ? localization.Get(LoansKeys.ContactNameRequired)
            : service.GetContacts().Any(contact => contact.Id != selected.Id &&
                string.Equals(contact.Name, name, StringComparison.OrdinalIgnoreCase))
                ? localization.Get(LoansKeys.ContactNameDuplicate)
                : null;
    }

    partial void OnSelectedContactChanging(ContactListItem? oldValue, ContactListItem? newValue)
    {
        if (draft is { } contact && oldValue?.Id == contact.Id)
        {
            CopyEditorFields(contact);
        }
    }

    partial void OnSelectedContactChanged(ContactListItem? value) => LoadContact();

    [RelayCommand]
    private void AddContact()
    {
        Error = string.Empty;
        StatusText = string.Empty;
        if (draft is { } activeDraft)
        {
            SelectedContact = Contacts.Single(contact => contact.Id == activeDraft.Id);
            return;
        }

        var baseName = LoansKeys.Text.Get(LoansKeys.NewContact);
        var existing = service.GetContacts().Select(contact => contact.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = baseName;
        for (var index = 2; existing.Contains(name); index++)
        {
            name = $"{baseName} {index}";
        }

        var newContact = new BorrowerDocument { Id = Guid.NewGuid().ToString("N"), Name = name };
        draft = newContact;
        var item = new ContactListItem(newContact.Id, newContact.Name, newContact.Name);
        Contacts.Add(item);
        SelectedContact = item;
    }

    [RelayCommand]
    private void SaveContact()
    {
        Error = string.Empty;
        if (SelectedContact is not { } selected)
        {
            return;
        }

        var localization = LoansKeys.Text;
        ValidateContactName();
        if (ContactNameValidationMessage is not null)
        {
            return;
        }

        try
        {
            var isDraft = draft?.Id == selected.Id;
            var contact = isDraft ? draft! : service.GetContact(selected.Id) ?? throw new ContactEditException();
            CopyEditorFields(contact);
            if (isDraft)
            {
                service.CreateContact(contact);
                draft = null;
            }
            else
            {
                service.SaveContact(contact);
            }

            Reload(contact.Id);
            StatusText = localization.Get(LoansKeys.ContactSaved);
            onChanged?.Invoke();
        }
        catch (ContactEditException)
        {
            ContactNameValidationMessage = localization.Get(LoansKeys.ContactNameDuplicate);
        }
    }

    [RelayCommand]
    private async Task DeleteContactAsync()
    {
        Error = string.Empty;
        if (SelectedContact is not { } selected)
        {
            return;
        }

        var localization = LoansKeys.Text;
        var index = Contacts.IndexOf(selected);
        if (draft?.Id == selected.Id)
        {
            draft = null;
            Reload();
            StatusText = string.Empty;
            return;
        }

        // No ConfigureAwait(false): the deletion below touches UI-bound state and must resume on the caller's context.
        if (confirmDelete is not null && !await ConfirmDeleteAsync(selected))
        {
            return;
        }

        try
        {
            service.DeleteContact(selected.Id);
            Reload();
            SelectedContact = Contacts.Count == 0 ? null : Contacts[Math.Min(index, Contacts.Count - 1)];
            StatusText = localization.Get(LoansKeys.ContactDeleted);
            onChanged?.Invoke();
        }
        catch (ContactEditException)
        {
            Error = localization.Get(LoansKeys.ContactInUse);
        }
    }

    private Task<bool> ConfirmDeleteAsync(ContactListItem selected)
    {
        var localization = LoansKeys.Text;
        return confirmDelete!(
            localization.Get(LoansKeys.DeleteContactTitle),
            localization.Format(LoansKeys.DeleteContactConfirm, selected.Name));
    }

    public void Import(string text)
    {
        Error = string.Empty;
        var localization = LoansKeys.Text;
        try
        {
            var parsed = VCardCodec.Parse(text);
            if (parsed.Count == 0)
            {
                StatusText = localization.Get(LoansKeys.ContactsImportEmpty);
                return;
            }

            var result = service.ImportContacts(parsed);
            Reload(SelectedContact?.Id);
            StatusText = localization.Format(LoansKeys.ContactsImported, result.Added, result.Updated);
            onChanged?.Invoke();
        }
        catch (Exception exception)
        {
            Error = localization.Format(LoansKeys.ContactsImportFailed, LoansKeys.DescribeException(exception));
        }
    }

    public string Export()
    {
        Error = string.Empty;
        var localization = LoansKeys.Text;
        try
        {
            var text = service.ExportContacts();
            StatusText = localization.Format(LoansKeys.ContactsExported, service.GetContacts().Count);
            return text;
        }
        catch (Exception exception)
        {
            Error = localization.Format(LoansKeys.ContactsExportFailed, LoansKeys.DescribeException(exception));
            return string.Empty;
        }
    }

    private void Reload(string? selectId = null)
    {
        selectId ??= SelectedContact?.Id;
        Contacts.Clear();
        foreach (var contact in service.GetContacts())
        {
            var display = string.IsNullOrWhiteSpace(contact.DisplayName) ? contact.Name : contact.DisplayName;
            Contacts.Add(new ContactListItem(contact.Id, contact.Name, display));
        }

        if (draft is { } contactDraft)
        {
            Contacts.Add(new ContactListItem(contactDraft.Id, contactDraft.Name, contactDraft.Name));
        }

        SelectedContact = Contacts.FirstOrDefault(contact => contact.Id == selectId) ?? Contacts.FirstOrDefault();
        if (SelectedContact is null)
        {
            LoadContact();
        }
    }

    private void CopyEditorFields(BorrowerDocument contact)
    {
        contact.Name = ContactName;
        contact.DisplayName = ContactDisplayName;
        contact.Comments = ContactComments;
        contact.Phone = ContactPhone;
        contact.Fax = ContactFax;
        contact.Email = ContactEmail;
        contact.WebPage = ContactWebPage;
        contact.Messenger = ContactMessenger;
        contact.Address = ContactAddress;
        contact.Company = ContactCompany;
        contact.Position = ContactPosition;
    }

    private void LoadContact()
    {
        ContactNameValidationMessage = null;
        Error = string.Empty;
        LentItems.Clear();
        var isDraft = draft is { } && draft.Id == SelectedContact?.Id;
        var contact = isDraft ? draft : SelectedContact is { } selected ? service.GetContact(selected.Id) : null;
        if (contact is null)
        {
            ContactName = string.Empty;
            ContactDisplayName = string.Empty;
            ContactComments = string.Empty;
            ContactPhone = string.Empty;
            ContactFax = string.Empty;
            ContactEmail = string.Empty;
            ContactWebPage = string.Empty;
            ContactMessenger = string.Empty;
            ContactAddress = string.Empty;
            ContactCompany = string.Empty;
            ContactPosition = string.Empty;
            HasLentItems = false;
            return;
        }

        ContactName = contact.Name;
        ContactDisplayName = contact.DisplayName;
        ContactComments = contact.Comments;
        ContactPhone = contact.Phone;
        ContactFax = contact.Fax;
        ContactEmail = contact.Email;
        ContactWebPage = contact.WebPage;
        ContactMessenger = contact.Messenger;
        ContactAddress = contact.Address;
        ContactCompany = contact.Company;
        ContactPosition = contact.Position;

        if (isDraft)
        {
            HasLentItems = false;
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var loan in service.GetActiveLoansForContact(contact.Id))
        {
            var parts = new List<string> { service.GetEntryName(loan.EntryId) };
            if (loan.LoanDate is { } loanDate)
            {
                parts.Add(LoansKeys.Text.Format(LoansKeys.LoanDateValue, loanDate));
            }

            if (loan.DueDate is { } dueDate)
            {
                parts.Add(LoansKeys.Text.Format(LoansKeys.LoanDueValue, dueDate));
            }

            if (loan.IsOverdue(today))
            {
                parts.Add(LoansKeys.Text.Get(LoansKeys.OverdueLoans));
            }

            LentItems.Add(new ContactLentItem(loan.EntryId, string.Join(" — ", parts)));
        }

        HasLentItems = LentItems.Count > 0;
    }
}
