using System;
using System.IO;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Models;

/// <summary>Short localization keys owned by the loans plugin, resolved in <see cref="Namespace"/>.</summary>
public static class LoansKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = TranslationNamespace.FromAssemblyName(
        typeof(LoansKeys).Assembly.GetName().Name, PluginId);

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    // Host core catalog, where every exception type already has a template.
    private static readonly ILocalizationScope CoreText = LocalizationService.Current.ForNamespace(CoreNamespace);

    // Plugin id from AssemblyInfo.cs; used only when the assembly falls outside the SkyCD.Plugin.* convention.
    private const string PluginId = "skycd.loans";

    private const string CoreNamespace = "core";

    /// <summary>
    /// Describes a failure in the user's language: this plugin's catalog first, then the core exception
    /// templates, then the raw message. The published localization package dropped its shared exception
    /// helper, so the plugin walks the same fallback chain over the SDK-derived key.
    /// </summary>
    internal static string DescribeException(Exception exception)
    {
        var key = ExceptionTranslationKey.FromType(exception.GetType());
        var fileName = (exception as FileNotFoundException)?.FileName;
        var arguments = ExceptionTranslationKey.GetArguments(exception);
        if (arguments.Length == 0 && fileName is { Length: > 0 })
        {
            arguments = [fileName];
        }

        var pluginText = Text.Format(key, arguments);
        if (pluginText != key)
        {
            return pluginText;
        }

        if (fileName is { Length: > 0 })
        {
            // The core catalog distinguishes a missing file from a failure on a known path.
            var detailedKey = key + "_with_file_name";
            var detailedText = CoreText.Format(detailedKey, arguments);
            if (detailedText != detailedKey)
            {
                return detailedText;
            }
        }

        var coreText = CoreText.Format(key, arguments);
        return coreText == key ? exception.Message : coreText;
    }

    public const string Loans = "dialog.loan.title";
    public const string Borrower = "dialog.loan.label";
    public const string ManageBorrowers = "window.general.manage_borrowers";
    public const string ContactsRequireCatalog = "window.contacts.require_catalog";
    public const string LoanDateLabel = "dialog.loan.date_label";
    public const string LoanDueLabel = "dialog.loan.due_label";
    public const string DateFormatHint = "window.general.date_format_hint";
    public const string LoanNote = "dialog.loan.note";
    public const string ToolbarLend = "toolbar.main.lend";
    public const string ToolbarReturn = "toolbar.main.return";
    public const string ToolbarEdit = "toolbar.main.edit";
    public const string Lending = "window.loans.label";
    public const string EditLending = "window.general.edit_lending";
    public const string ConfirmReturn = "window.general.confirm_return";
    public const string NoActiveLoansToReturn = "window.general.no_active_loans_to_return";
    public const string MarkLent = "window.general.mark_lent";
    public const string MarkReturned = "window.general.mark_returned";
    public const string ImportLegacyLoans = "window.general.import_legacy_loans";
    public const string LoanHistory = "dialog.loan.history";
    public const string NoLoanHistory = "window.general.no_loan_history";
    public const string LoanChangesSave = "dialog.loan.changes_save";
    public const string LoanInvalidEdit = "dialog.loan.invalid_edit";
    public const string ActiveLoans = "window.general.active_loans";
    public const string OverdueLoans = "window.general.overdue_loans";
    public const string LentTo = "window.general.lent_to";
    public const string LoanReturnedOn = "dialog.loan.returned_on";
    public const string LoanDateValue = "dialog.loan.date_value";
    public const string LoanDueValue = "dialog.loan.due_value";
    public const string LoanBadge = "dialog.loan.badge";
    public const string LoanOverdueBadge = "dialog.loan.overdue_badge";
    public const string ContactLentItems = "dialog.contact.lent_items";
    public const string NoLentItems = "window.general.no_lent_items";
    public const string ManageContacts = "window.general.manage_contacts";
    public const string Contacts = "window.contacts.label";
    public const string ChooseContactHint = "dialog.contact.choose_hint";
    public const string ContactIdentity = "dialog.contact.identity";
    public const string ContactChannels = "dialog.contact.channels";
    public const string ContactWork = "dialog.contact.work";
    public const string ContactMethodType = "dialog.contact.method_type";
    public const string ContactMethodValue = "dialog.contact.method_value";
    public const string AddContactMethod = "dialog.contact.add_method";
    public const string RemoveContactMethod = "dialog.contact.remove_method";
    public const string ContactType = "dialog.contact.type";
    public const string ContactValue = "dialog.contact.value";
    public const string ContactDetails = "dialog.contact.details";
    public const string ContactDisplayName = "dialog.contact.display_name";
    public const string ContactName = "dialog.contact.name";
    public const string ContactComments = "dialog.contact.comments";
    public const string ContactPhone = "dialog.contact.phone";
    public const string ContactFax = "dialog.contact.fax";
    public const string ContactEmail = "dialog.contact.email";
    public const string ContactWebPage = "dialog.contact.web_page";
    public const string ContactMessenger = "dialog.contact.messenger";
    public const string ContactAddress = "dialog.contact.address";
    public const string ContactCompany = "dialog.contact.company";
    public const string ContactPosition = "dialog.contact.position";
    public const string NewContact = "window.general.new_contact";
    public const string DeleteContact = "window.general.delete_contact";
    public const string DeleteContactTitle = "window.general.delete_contact_title";
    public const string DeleteContactConfirm = "window.general.delete_contact_confirm";
    public const string SaveContact = "window.general.save_contact";
    public const string ImportContacts = "window.general.import_contacts";
    public const string ExportContacts = "window.general.export_contacts";
    public const string ContactNameRequired = "message.general.contact_name_required";
    public const string ContactNameDuplicate = "message.general.contact_name_duplicate";
    public const string ContactInUse = "dialog.contact.in_use";
    public const string ContactSaved = "dialog.contact.saved";
    public const string ContactDeleted = "dialog.contact.deleted";
    public const string ContactsImported = "window.contacts.imported";
    public const string ContactsImportEmpty = "window.contacts.import_empty";
    public const string ContactsImportFailed = "message.general.contacts_import_failed";
    public const string ContactsExported = "window.contacts.exported";
    public const string ContactsExportFailed = "message.general.contacts_export_failed";
    public const string VCardFiles = "window.general.v_card_files";
}
