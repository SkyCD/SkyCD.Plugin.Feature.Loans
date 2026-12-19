using System;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Feature.Loans.Exceptions;
using SkyCD.Plugin.Feature.Loans.Import;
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
    IPluginCapability, IHasSecretProperties, ICatalogFeaturePluginCapability,
    IMenuPluginCapability, IPluginConfigurationCapability
{
    private readonly Func<string, string> getText;

    private readonly IUserConfigurationService configuration;

    public LoansPlugin(IUserConfigurationService configuration,
        ITranslationService? registry = null, ICatalogCollection? catalog = null,
        IPluginDatabaseService? storage = null)
    {
        this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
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
    private const string ImportLoansCommandId = "skycd.loans.importLegacy";
    private const string ContactsCommandId = "skycd.loans.contacts";
    private const string ContactsPageId = "contacts";
    private const string DetailsTabKey = "skycd.loans.details";
    private const string EntryIdProperty = "EntryId";

    private readonly ICatalogCollection? catalog;
    private readonly IPluginDatabaseService? storage;
    private CatalogLoanService? cachedService;

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new(ContactsPageId, getText(LoansKeys.Contacts), Order: -30)];

    /// <inheritdoc />
    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!request.ConfigurationId.Equals(ContactsPageId, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new PluginConfigurationPage(
                () => new ConfigurationMessageView { Text = $"Unsupported configuration '{request.ConfigurationId}'." },
                _ => Task.FromResult(new PluginConfigurationResult
                {
                    Success = false,
                    Error = $"Unsupported configuration '{request.ConfigurationId}'."
                })));
        }

        return Task.FromResult(new PluginConfigurationPage(
            () => Service() is { } service
                ? new ContactsView
                {
                    DataContext = new ContactsDialogViewModel(service, Invalidate,
                        async (title, question) => await CatalogQuestionDialog.AskAsync(title, question,
                            icon: QuestionIcon.Question) == SkyCD.UI.Dialogs.QuestionResult.Yes)
                }
                : new ConfigurationMessageView { Text = getText(LoansKeys.ContactsRequireCatalog) },
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = request.CurrentSettings
                });
            }));
    }

    private Task OpenContactsAsync() => configuration.OpenPageAsync(ContactsPageId);

    /// <inheritdoc />
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogItem> entries)
    {
        var service = Service();
        if (service is null)
        {
            return [];
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var decorations = new List<EntryDecoration>();
        foreach (var entry in entries)
        {
            if (GetActiveLoan(entry) is { } loan)
            {
                var overdue = loan.IsOverdue(today);
                decorations.Add(new EntryDecoration(entry.Id,
                    getText(overdue ? LoansKeys.LoanOverdueBadge : LoansKeys.LoanBadge), "↗",
                    service.GetBorrowerName(loan), overdue));
            }
        }

        return decorations;
    }

    private static LoanDocument? GetActiveLoan(CatalogItem entry) =>
        CatalogLoanService.ReadHistory(entry).Where(loan => loan.IsActive)
            .OrderByDescending(loan => loan.LoanDate, StringComparer.Ordinal).ThenBy(loan => loan.Id, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            "skycd.loans.lentTo",
            getText(LoansKeys.LentTo),
            55,
            entry => GetActiveLoan(entry) is { } loan ? Service()?.GetBorrowerName(loan) : null)
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        string? Borrower(CatalogItem entry) =>
            GetActiveLoan(entry) is { } loan ? Service()?.GetBorrowerName(loan) : null;
        return
        [
            new(
                "skycd.loans.active",
                getText(LoansKeys.ActiveLoans),
                entry => GetActiveLoan(entry) is not null),
            new(
                "skycd.loans.overdue",
                getText(LoansKeys.OverdueLoans),
                entry => GetActiveLoan(entry)?.IsOverdue(DateOnly.FromDateTime(DateTime.Today)) == true),
            new(
                "skycd.loans.borrower",
                getText(LoansKeys.Borrower),
                entry => Borrower(entry) is not null,
                entry => Borrower(entry))
        ];
    }

    /// <inheritdoc />
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() =>
    [
        new(LendCommandId, getText(LoansKeys.MarkLent), 50) { AppliesTo = IsLendable },
        new(ReturnCommandId, getText(LoansKeys.MarkReturned), 51) { AppliesTo = HasActiveLoan },
        new(EditCommandId, getText(LoansKeys.EditLending), 52) { AppliesTo = HasActiveLoan },
        new(HistoryCommandId, getText(LoansKeys.LoanHistory), 53)
    ];

    public IReadOnlyList<ToolbarContribution> GetToolbars() =>
    [
        new("skycd.loans.lending", getText(LoansKeys.Lending), 50,
        [
            new(LendCommandId, "ToolbarIcon.AddItem") { Label = getText(LoansKeys.ToolbarLend) },
            new(ReturnCommandId, "ToolbarIcon.Undo") { Label = getText(LoansKeys.ToolbarReturn) },
            new(EditCommandId, "ToolbarIcon.Properties") { Label = getText(LoansKeys.ToolbarEdit) }
        ])
    ];

    private static bool IsLendable(CatalogItem entry) => entry.Kind == CatalogItemKind.Media;

    private bool HasActiveLoan(CatalogItem entry) =>
        IsLendable(entry) && Service()?.GetHistory(entry.Id).Any(loan => loan.IsActive) == true;

    /// <inheritdoc />
    public IReadOnlyList<EntryDetailsTabContribution> GetEntryDetailsTabs(CatalogItem entry)
    {
        if (Service() is not { } service)
        {
            return [];
        }

        return
        [
            new(
                DetailsTabKey,
                getText(LoansKeys.Loans),
                10,
                () => new EntryDetailsTab(() =>
                {
                    var editor = new LoanDialogViewModel(service, entry.Id, Invalidate, OpenContactsAsync);
                    return new LoanEditor { DataContext = editor };
                }))
        ];
    }

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogItem entry,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(commandId, [entry], cancellationToken);

    public async Task<bool> ExecuteEntryCommandAsync(string commandId, IReadOnlyList<CatalogItem> entries,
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
            var editor = new LoanDialogViewModel(service, entry.Id, () =>
            {
                Invalidate();
                window.Close(true);
            }, OpenContactsAsync, isPopup: true, editLoan: isEdit ? active : null);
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

        var changed = false;
        try
        {
            foreach (var loan in active)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await service.ReturnAsync(loan.EntryId, loan.Id, today);
                changed = true;
            }
        }
        finally
        {
            if (changed)
            {
                Invalidate();
            }
        }
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
        [new(ImportLoansCommandId, getText(LoansKeys.ImportLegacyLoans), "Tools", 40)
        {
            CanExecute = context => catalog is not null && storage is not null && context.HasCatalogEntries
        }];

    /// <inheritdoc />
    public IReadOnlyCollection<MenuContribution> GetContextMenuContributions() =>
    [
        new(LendCommandId, getText(LoansKeys.MarkLent), "Loans", 10),
        new(ReturnCommandId, getText(LoansKeys.MarkReturned), "Loans", 20),
        new(EditCommandId, getText(LoansKeys.EditLending), "Loans", 25),
        new(HistoryCommandId, getText(LoansKeys.LoanHistory), "Loans", 30),
        new(ContactsCommandId, getText(LoansKeys.ManageContacts), "Loans", 40)
    ];

    /// <inheritdoc />
    public async Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default)
    {
        if (commandId == ImportLoansCommandId && catalog is not null)
        {
            using var active = catalog.Active;
            var warnings = await ImportLegacyLoansAsync(await active.Items.GetAll(cancellationToken).ToArrayAsync(cancellationToken), cancellationToken);
            if (warnings.Count > 0)
            {
                await CatalogQuestionDialog.AskAsync(getText(LoansKeys.ImportLegacyLoans), string.Join(Environment.NewLine, warnings),
                    SkyCD.UI.Dialogs.QuestionButtons.Ok, icon: QuestionIcon.Information);
            }
            return;
        }

        if (commandId == ContactsCommandId)
        {
            await configuration.OpenPageAsync(ContactsPageId, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Properties?.GetValueOrDefault(EntryIdProperty) is not { Length: > 0 } entryId)
        {
            return;
        }

        await ExecuteEntryCommandAsync(commandId,
            new CatalogItem(entryId, string.Empty, CatalogItemKind.File), cancellationToken).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<string>> ImportLegacyLoansAsync(IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken = default)
    {
        if (Service() is not { } service || entries.Count == 0)
        {
            return [];
        }

        var warnings = await new ImportedLoanMapper(service).ImportAsync(entries, cancellationToken);
        Invalidate();
        return warnings;
    }

    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LoansPlugin).Assembly, "SkyCD.Plugin.Feature.Loans.Translations.");

    private void Invalidate()
    {
        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private CatalogLoanService? Service() => catalog is null || storage is null
        ? null
        : cachedService ??= new CatalogLoanService(catalog, storage);

}
