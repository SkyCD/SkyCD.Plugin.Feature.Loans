using System;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Catalog.Decorations;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Localization;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Dialogs;
using SkyCD.Plugin.Feature.Loans.Exceptions;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Views;
using SkyCD.UI.Localization;
using SkyCD.UI.Dialogs;
using QuestionDialog = SkyCD.UI.Controls.Dialogs.QuestionDialog;
using CatalogQuestionDialog = SkyCD.UI.Dialogs.QuestionDialog;

namespace SkyCD.Plugin.Feature.Loans;

/// <summary>
/// First-party catalog feature plugin that tracks item loans and borrowers. The storage, service, view
/// models, views and localization live in this assembly; the host only renders the contributions.
/// </summary>
public sealed class LoansPlugin :
    IPluginCapability, IHasSecretProperties, ICatalogItemDecorationsCapability, IDetailsColumnsCapability, IToolbarCapability, IPropertiesTabsCapability,
    IMenuPluginCapability, IPluginConfigurationCapability
{
    private readonly Func<string, string> getText;

    private readonly IUserInterfaceService userInterface;

    public LoansPlugin(IUserInterfaceService userInterface,
        ITranslationService? registry = null, ICatalogCollection? catalog = null,
        IPluginDatabaseService? storage = null)
    {
        this.userInterface = userInterface ?? throw new ArgumentNullException(nameof(userInterface));
        this.catalog = catalog;
        this.storage = storage;
        getText = registry is null ? key => LoansKeys.Text.Get(key) : registry.Get;
        registry?.RegisterCatalog(Catalogs);
    }

    public string[] SecretPropertiesNames => [$"{CatalogLoanService.HistoryProperty}.{LoanHistory.PrivateField}"];

    internal const string PluginId = "skycd.loans";

    private const string LendCommandId = "skycd.loans.lend";
    private const string ReturnCommandId = "skycd.loans.return";
    private const string EditCommandId = "skycd.loans.edit";
    private const string HistoryCommandId = "skycd.loans.history";
    private const string ContactsCommandId = "skycd.loans.contacts";
    private const string ContactsPageId = "contacts";
    private const string DetailsTabKey = "skycd.loans.details";

    private readonly ICatalogCollection? catalog;
    private readonly IPluginDatabaseService? storage;
    private CatalogLoanService? cachedService;

    /// <inheritdoc />
    public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, IPluginConfigurationPage> ConfigurationPages =>
        new Dictionary<string, IPluginConfigurationPage> { [ContactsPageId] = new Configuration.ContactsConfigurationPage(this) };

    internal string ContactsTitle => getText(LoansKeys.Contacts);

    internal object CreateContactsContent() => Service() is { } service
        ? new ContactsView
        {
            DataContext = new ContactsDialogViewModel(service, confirmDelete:
                async (title, question) => await CatalogQuestionDialog.AskAsync(title, question,
                    icon: QuestionIcon.Question) == SkyCD.UI.Dialogs.QuestionResult.Yes)
        }
        : new ConfigurationMessageView { Text = getText(LoansKeys.ContactsRequireCatalog) };

    private Task OpenContactsAsync() => OpenContactsAsync(CancellationToken.None);

    internal Task OpenContactsAsync(CancellationToken cancellationToken) =>
        userInterface.AvailableConfigurationPages.TryGetValue($"plugin:{PluginId}/{ContactsPageId}", out var page)
            ? page.OpenAsync(cancellationToken) : Task.CompletedTask;

    /// <inheritdoc />
    public IReadOnlyCollection<ICatalogItemDecoration> CatalogItemDecorations =>
        Service() is { } service ? [new LoanDecoration(GetActiveLoan, service, getText)] : [];

    internal static LoanDocument? GetActiveLoan(CatalogItem entry) =>
        CatalogLoanService.ReadHistory(entry).Where(loan => loan.IsActive)
            .OrderByDescending(loan => loan.LoanDate, StringComparer.Ordinal).ThenBy(loan => loan.Id, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <inheritdoc />
    public IReadOnlyList<IDetailsColumn> DetailsColumns =>
    [
        new LoanBorrowerColumn(this, "skycd.loans.lentTo", getText(LoansKeys.LentTo), true),
        new LoanPresenceColumn("skycd.loans.active", getText(LoansKeys.ActiveLoans), false),
        new LoanPresenceColumn("skycd.loans.overdue", getText(LoansKeys.OverdueLoans), true),
        new LoanBorrowerColumn(this, "skycd.loans.borrower", getText(LoansKeys.Borrower), false)
    ];

    internal string? GetBorrowerName(CatalogItem entry) =>
        GetActiveLoan(entry) is { } loan ? Service()?.GetBorrowerName(loan) : null;

    public IReadOnlyList<IToolbar> Toolbars =>
    [
        new PluginToolbar("skycd.loans.lending", getText(LoansKeys.Lending), 50,
        [
            CreateLoanItem(LendCommandId, getText(LoansKeys.ToolbarLend), selection => selection.Count > 0 && selection.All(IsLendable)) with
            { Icon = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><path fill=\"#5487ac\" fill-rule=\"evenodd\" d=\"M7,0.5 L8,0.5 L8,15.5 L7,15.5 Z M0.5,7 L15.5,7 L15.5,8 L0.5,8 Z\"/></svg>"u8.ToArray() },
            CreateLoanItem(ReturnCommandId, getText(LoansKeys.ToolbarReturn), selection => selection.Count > 0 && selection.All(HasActiveLoan)) with
            { Icon = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><path fill=\"#5487ac\" fill-rule=\"evenodd\" d=\"M0.5,7.5 L5.5,3.5 L5.5,6 L9.5,6 A5,5 0 0 1 14.5,11 L14.5,14.5 L12.5,14.5 L12.5,11 A3,3 0 0 0 9.5,8 L5.5,8 L5.5,11.5 Z\"/></svg>"u8.ToArray() },
            CreateLoanItem(EditCommandId, getText(LoansKeys.ToolbarEdit), selection => selection.Count > 0 && selection.All(HasActiveLoan)) with
            { Icon = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><path fill=\"#5487ac\" fill-rule=\"evenodd\" d=\"M0.5,2.5 L15.5,2.5 L15.5,13.5 L0.5,13.5 Z M1.5,3.5 L1.5,12.5 L14.5,12.5 L14.5,3.5 Z M3.5,5.5 L7,5.5 L7,10.5 L3.5,10.5 Z M8.5,5.5 L12.5,5.5 L12.5,7 L8.5,7 Z M8.5,8 L12.5,8 L12.5,9.5 L8.5,9.5\"/></svg>"u8.ToArray() }
        ])
    ];

    private static bool IsLendable(CatalogItem entry) => entry.Kind == CatalogItemKind.Media;

    private bool HasActiveLoan(CatalogItem entry) =>
        IsLendable(entry) && Service()?.GetHistory(entry.Id).Any(loan => loan.IsActive) == true;

    /// <inheritdoc />
    public IReadOnlyList<ICatalogItemPropertiesTab> GetEntryDetailsTabs(CatalogItem entry)
    {
        if (Service() is not { } service)
        {
            return [];
        }

        return
        [
            new LoanPropertiesTab(DetailsTabKey, getText(LoansKeys.Loans), service, entry.Id, OpenContactsAsync)
        ];
    }

    private async Task<bool> ExecuteLoanActionAsync(string commandId, IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0 || Service() is not { } service)
        {
            return false;
        }

        if (commandId == HistoryCommandId)
        {
            DetailsTabRequested?.Invoke(this, new EntryDetailsTabRequestEventArgs(entries[0].Id, DetailsTabKey));
            return false;
        }

        if (commandId is not (LendCommandId or ReturnCommandId or EditCommandId)
            || !entries.All(IsLendable)
            || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
        {
            return false;
        }

        if (commandId == ReturnCommandId)
        {
            var title = getText(LoansKeys.MarkReturned);
            return await ReturnSelectedAsync(
                service,
                entries,
                () => QuestionDialog.ShowAsync(title, getText(LoansKeys.ConfirmReturn), "↩️"),
                () => CatalogQuestionDialog.AskAsync(title, getText(LoansKeys.NoActiveLoansToReturn),
                    SkyCD.UI.Dialogs.QuestionButtons.Ok, icon: QuestionIcon.Information),
                cancellationToken);
        }

        var isEdit = commandId == EditCommandId;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var active = service.GetHistory(entry.Id).FirstOrDefault(loan => loan.IsActive);
            var title = getText(isEdit ? LoansKeys.EditLending : LoansKeys.MarkLent);
            if (isEdit && active is null)
            {
                continue;
            }

            var window = new Window
            {
                Title = $"{title} — {entry.Name}",
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };
            var editor = new LoanDialogViewModel(service, entry.Id, () => window.Close(true), OpenContactsAsync, isPopup: true, editLoan: isEdit ? active : null);
            window.Content = new LoanEditor { DataContext = editor };
            if (!await window.ShowDialog<bool>(owner))
            {
                break;
            }
        }

        return false;
    }

    internal async Task<bool> ReturnSelectedAsync(CatalogLoanService service, IReadOnlyList<CatalogItem> entries,
        Func<Task<bool>> confirmAsync, Func<Task> showNoActiveLoansAsync, CancellationToken cancellationToken = default)
    {
        var active = entries.Select(entry => service.GetHistory(entry.Id).FirstOrDefault(loan => loan.IsActive))
            .OfType<LoanDocument>().ToArray();
        if (active.Length == 0)
        {
            await showNoActiveLoansAsync();
            return false;
        }

        if (!await confirmAsync())
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (active.Any(loan => LoanDocument.TryReadDate(loan.LoanDate, out var lent) && today < lent))
        {
            throw new LoanEditException();
        }

        foreach (var loan in active)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await service.ReturnAsync(loan.EntryId, loan.Id, today);
        }
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];

    /// <inheritdoc />
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions =>
    [
        new PluginMenuItem("skycd.loans.menu", getText(LoansKeys.Loans), Order: 10)
        {
            Submenus =
            [
                CreateLoanItem(LendCommandId, getText(LoansKeys.MarkLent), selection => selection.Count > 0 && selection.All(IsLendable)),
                CreateLoanItem(ReturnCommandId, getText(LoansKeys.MarkReturned), selection => selection.Count > 0 && selection.All(HasActiveLoan)),
                CreateLoanItem(EditCommandId, getText(LoansKeys.EditLending), selection => selection.Count > 0 && selection.All(HasActiveLoan)),
                CreateLoanItem(HistoryCommandId, getText(LoansKeys.LoanHistory), selection => selection.Count > 0),
                new PluginMenuItem(ContactsCommandId, getText(LoansKeys.ManageContacts)) { Run = (_, _, token) => OpenContactsAsync(token) }
            ]
        }
    ];

    private PluginMenuItem CreateLoanItem(string id, string title, Func<IReadOnlyCollection<CatalogItem>, bool> enabled) =>
        new(id, title)
        {
            Enabled = (_, selection) => Task.FromResult(enabled(selection)),
            Run = async (_, selection, token) => { if (enabled(selection)) await ExecuteLoanActionAsync(id, selection.ToArray(), token); }
        };

    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LoansPlugin).Assembly, "SkyCD.Plugin.Feature.Loans.Translations.");

    private CatalogLoanService? Service() => catalog is null || storage is null
        ? null
        : cachedService ??= new CatalogLoanService(catalog, storage);

}
