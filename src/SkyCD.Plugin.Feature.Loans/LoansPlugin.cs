using System;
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
    IActivatablePluginCapability, ICatalogFeaturePluginCapability,
    ICatalogAuxiliaryDataProvider, ICatalogImportPluginCapability,
    IMenuPluginCapability, IPluginConfigurationCapability
{
    private readonly Func<string, string> getText;

    private readonly IUserConfigurationService configuration;

    public LoansPlugin(IUserConfigurationService configuration,
        ITranslationService? registry = null, ICatalogService? catalog = null,
        IPluginDatabaseService? storage = null)
    {
        this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        this.catalog = catalog;
        this.storage = storage;
        getText = registry is null ? key => LoansKeys.Text.Get(key) : registry.Get;
        registry?.RegisterCatalog(Catalogs);
    }

    private const string LendCommandId = "skycd.loans.lend";
    private const string ReturnCommandId = "skycd.loans.return";
    private const string EditCommandId = "skycd.loans.edit";
    private const string HistoryCommandId = "skycd.loans.history";
    private const string ContactsCommandId = "skycd.loans.contacts";
    private const string ContactsPageId = "contacts";
    private const string DetailsTabKey = "skycd.loans.details";
    private const string EntryIdProperty = "EntryId";

    private readonly Dictionary<string, (string Borrower, bool Overdue)> activeLoans = new(StringComparer.Ordinal);
    private readonly ICatalogService? catalog;
    private readonly IPluginDatabaseService? storage;
    private CatalogLoanService? cachedService;

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

    /// <inheritdoc />
    public Task ActivateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (catalog?.Session is { } session)
        {
            session.Changed += OnCatalogChanged;
            OnCatalogChanged(this, EventArgs.Empty);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeactivateAsync(CancellationToken cancellationToken = default)
    {
        if (catalog?.Session is { } session)
        {
            session.Changed -= OnCatalogChanged;
        }

        cachedService = null;
        activeLoans.Clear();
        return Task.CompletedTask;
    }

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
                            icon: QuestionIcon.Question) == QuestionResult.Yes)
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
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogRecord> entries)
    {
        RefreshActiveLoans();
        return activeLoans.Count == 0
            ? []
            : [.. entries.Where(entry => activeLoans.ContainsKey(entry.Id)).Select(entry =>
            {
                var state = activeLoans[entry.Id];
                return new EntryDecoration(
                    entry.Id,
                    getText(state.Overdue ? LoansKeys.LoanOverdueBadge : LoansKeys.LoanBadge),
                    "↗",
                    state.Borrower,
                    state.Overdue);
            })];
    }

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            "skycd.loans.lentTo",
            getText(LoansKeys.LentTo),
            55,
            entry => activeLoans.TryGetValue(entry.Id, out var state) ? state.Borrower : null)
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        RefreshActiveLoans();
        string? Borrower(string entryId) =>
            activeLoans.TryGetValue(entryId, out var state) ? state.Borrower : null;
        return
        [
            new(
                "skycd.loans.active",
                getText(LoansKeys.ActiveLoans),
                entry => activeLoans.ContainsKey(entry.Id)),
            new(
                "skycd.loans.overdue",
                getText(LoansKeys.OverdueLoans),
                entry => activeLoans.TryGetValue(entry.Id, out var state) && state.Overdue),
            new(
                "skycd.loans.borrower",
                getText(LoansKeys.Borrower),
                entry => Borrower(entry.Id) is not null,
                entry => Borrower(entry.Id))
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

    private static bool IsLendable(CatalogRecord entry) => entry.Kind == CatalogRecordKind.Media;

    private bool HasActiveLoan(CatalogRecord entry) =>
        IsLendable(entry) && Service()?.GetHistory(entry.Id).Any(loan => loan.IsActive) == true;

    /// <inheritdoc />
    public IReadOnlyList<EntryDetailsTabContribution> GetEntryDetailsTabs(CatalogRecord entry)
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
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogRecord entry,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(commandId, [entry], cancellationToken);

    public async Task<bool> ExecuteEntryCommandAsync(string commandId, IReadOnlyList<CatalogRecord> entries,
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
                    QuestionButtons.Ok, icon: QuestionIcon.Information),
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

    internal async Task<bool> ReturnSelectedAsync(CatalogLoanService service, IReadOnlyList<CatalogRecord> entries,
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
        service.Return(active, DateOnly.FromDateTime(DateTime.Today));
        Invalidate();
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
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
            new CatalogRecord(entryId, string.Empty, CatalogRecordKind.File), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ImportOutcome?> OnEntriesImportedAsync(IReadOnlyList<CatalogRecord> entries,
        CancellationToken cancellationToken = default)
    {
        if (Service() is not { } service || entries.Count == 0)
        {
            return null;
        }

        return await Task.Run(() =>
        {
            var warnings = new ImportedLoanMapper(service).Import(entries);
            if (warnings.Count > 0)
            {
                Invalidate();
            }

            return new ImportOutcome(warnings, entries.Count);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IReadOnlyList<CatalogAuxiliaryDataGroup> GetAuxiliaryData()
    {
        if (Service() is not { } service)
        {
            return [];
        }

        var groups = new List<CatalogAuxiliaryDataGroup>();
        var activeLoans = service.GetActiveLoans(DateOnly.FromDateTime(DateTime.Today));
        if (activeLoans.Count > 0)
        {
            groups.Add(new CatalogAuxiliaryDataGroup(
                FileFormatDataLossCategories.Loans,
                "activeLoans",
                activeLoans.Count,
                Sample(activeLoans.Values.Select(static loan => loan.Borrower))));
        }

        var contacts = service.GetBorrowers();
        if (contacts.Count > 0)
        {
            groups.Add(new CatalogAuxiliaryDataGroup(
                FileFormatDataLossCategories.Borrowers,
                "contacts",
                contacts.Count,
                Sample(contacts.Select(static contact => contact.Name))));
        }

        return groups;
    }

    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LoansPlugin).Assembly, "SkyCD.Plugin.Feature.Loans.Translations.");

    private static string? Sample(IEnumerable<string> names)
    {
        var sample = names
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
        return sample.Count == 0 ? null : string.Join(", ", sample);
    }

    private void OnCatalogChanged(object? sender, EventArgs args)
    {
        cachedService = null;
        if (catalog?.Session is { IsOpen: true } session)
        {
            session.EnsureStatus(new CatalogStatusDefinition("status-loaned-out", "Loaned Out", "Lucide:Handshake",
                "#F97316", [CatalogRecordKind.Media, CatalogRecordKind.File]));
        }

        Invalidate();
    }

    private void Invalidate()
    {
        activeLoans.Clear();
        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private CatalogLoanService? Service()
    {
        if (catalog?.Session?.IsOpen != true || storage is null)
        {
            return null;
        }

        return cachedService ??= new CatalogLoanService(catalog, storage)
        {
            CatalogPath = catalog.OpenedCatalogPath ?? string.Empty
        };
    }

    private void RefreshActiveLoans()
    {
        activeLoans.Clear();
        if (Service() is not { } service)
        {
            return;
        }

        foreach (var (entryId, state) in service.GetActiveLoans(DateOnly.FromDateTime(DateTime.Today)))
        {
            activeLoans[entryId] = state;
        }
    }

}
