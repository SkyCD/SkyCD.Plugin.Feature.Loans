using System;
using SkyCD.SDK.Models;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Plugin.Feature.Loans.Tests;

public sealed class LoansPluginGatingTests
{
    private static readonly CatalogItem Entry = new("book", "Book", CatalogItemKind.File)
    {
        Path = @"C:\catalog\book",
        Size = 42,
        Properties = new SkyCD.SDK.Properties.PropertiesCollection
        {
            ["Borrower"] = "Alice",
            ["LoanDate"] = "2024-03-01"
        }
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportLegacyLoans_ReportsImportedLoansAndBorrowers(bool useJsonProperties)
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var repository = OpenCatalog(database);
        repository.Save("book", new CatalogDocument { Id = "book", Name = "Book" });
        var plugin = LoansTestHost.CreatePlugin(CreateProvider(repository));

        var entry = useJsonProperties
            ? Entry with
            {
                Properties = new SkyCD.SDK.Properties.PropertiesCollection
                {
                    ["borrower"] = JsonSerializer.SerializeToElement(" Alice "),
                    ["LOANDATE"] = JsonSerializer.SerializeToElement("2024-03-01"),
                    ["LoanUid"] = JsonSerializer.SerializeToElement(42)
                }
            }
            : Entry;
        var warnings = await plugin.ImportLegacyLoansAsync([entry]);
        Assert.Empty(warnings);
        var service = LoansTestHost.OpenService(repository);
        var loan = Assert.Single(service.GetHistory("book"));
        Assert.Equal("2024-03-01", loan.LoanDate);
        Assert.Equal(useJsonProperties ? "42" : null, loan.SourceId);

        Assert.Equal("Alice", Assert.Single(service.GetBorrowers()).Name);
    }

    [Fact]
    public async Task DisabledPluginLeavesImportedPropertiesPlainAndContributesNoSurfaces()
    {
        using var workspace = new TestWorkspace();
        using (var database = OpenDatabase(workspace.Root))
        {
            var repository = OpenCatalog(database);
            repository.Save("book", new CatalogDocument
            {
                Id = "book",
                Name = "Book",
                Properties = new PropertiesCollection
                {
                    ["Borrower"] = "Alice",
                    ["LoanDate"] = "2024-03-01"
                }
            });

            var features = new CatalogFeatureExtensionManager([]);
            Assert.Empty(features.GetDecorations([Entry]));
            Assert.Empty(features.GetDetailsColumns());
            Assert.Empty(features.GetAdvancedSearchFields());
            Assert.Empty(features.GetEntryCommands());
            Assert.Empty(features.GetEntryDetailsTabs(Entry));
            Assert.False(await features.ExecuteEntryCommandAsync("skycd.loans.lend", Entry));

            Assert.Equal("Alice", repository.Get("book")!.Properties["Borrower"]);
            Assert.Equal("2024-03-01", repository.Get("book")!.Properties["LoanDate"]);
        }

        using var reopened = OpenDatabase(workspace.Root);
        var loans = LoansTestHost.OpenService(OpenCatalog(reopened));
        Assert.Empty(loans.GetHistory("book"));
        Assert.Empty(loans.GetBorrowers());
    }

    [Fact]
    public async Task EnabledPluginCreatesLoansAndRestoresSurfacesAfterReEnable()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var repository = OpenCatalog(database);
        repository.Save("book", new CatalogDocument { Id = "book", Name = "Book" });
        var provider = CreateProvider(repository);

        var plugin = LoansTestHost.CreatePlugin(provider);
        var features = new CatalogFeatureExtensionManager([plugin]);
        var toolbar = Assert.Single(features.GetToolbars());
        var commands = features.GetToolbarCommands(toolbar.Id);
        var media = Entry with { Kind = CatalogItemKind.Media };
        var unloanedMedia = media with { Id = "unloaned" };
        var lend = Assert.Single(commands, binding => binding.Button.CommandId == "skycd.loans.lend").Command;
        var loanActions = commands.Where(binding => binding.Button.CommandId != lend.CommandId).ToArray();
        Assert.Equal(2, loanActions.Length);
        Assert.True(CatalogFeatureExtensionManager.CanExecute(lend, [media]));
        Assert.All(loanActions, binding => Assert.False(CatalogFeatureExtensionManager.CanExecute(binding.Command, [media])));

        var warnings = await plugin
            .ImportLegacyLoansAsync([Entry]);
        Assert.Empty(warnings);

        Assert.All(loanActions, binding =>
        {
            Assert.True(CatalogFeatureExtensionManager.CanExecute(binding.Command, [media]));
            Assert.False(CatalogFeatureExtensionManager.CanExecute(binding.Command, [unloanedMedia]));
            Assert.False(CatalogFeatureExtensionManager.CanExecute(binding.Command, [media, unloanedMedia]));
        });
        var loanedEntry = Entry with { Properties = new SkyCD.SDK.Properties.PropertiesCollection(repository.Get(Entry.Id)!.Properties) };
        var decoration = Assert.Single(features.GetDecorations([loanedEntry]));
        Assert.Equal("book", decoration.EntryId);
        Assert.False(decoration.Attention);
        Assert.Equal("Alice", decoration.Tooltip);

        var column = Assert.Single(features.GetDetailsColumns());
        Assert.Equal("Alice", column.SelectValue(loanedEntry));
        Assert.Equal(4, features.GetEntryCommands().Count);

        var loansTab = Assert.Single(features.GetEntryDetailsTabs(loanedEntry));
        Assert.Equal("skycd.loans.details", loansTab.Key);
        Assert.EndsWith("Loans", loansTab.Title, StringComparison.Ordinal);

        var searchFields = features.GetAdvancedSearchFields();
        Assert.Equal(3, searchFields.Count);
        var activeField = Assert.Single(searchFields, field => field.Key == "skycd.loans.active");
        Assert.True(activeField.Matches(loanedEntry));
        var overdueField = Assert.Single(searchFields, field => field.Key == "skycd.loans.overdue");
        Assert.False(overdueField.Matches(loanedEntry));
        var borrowerField = Assert.Single(searchFields, field => field.Key == "skycd.loans.borrower");
        Assert.Equal("Alice", borrowerField.SelectValue?.Invoke(loanedEntry));

        var reEnabled = LoansTestHost.CreatePlugin(provider);
        var restored = new CatalogFeatureExtensionManager([reEnabled]);
        Assert.Single(restored.GetDecorations([loanedEntry]));
        Assert.Single(restored.GetDetailsColumns());

        EntryDetailsTabRequestEventArgs? tabRequest = null;
        features.DetailsTabRequested += (_, args) => tabRequest = args;

        Assert.False(await features.ExecuteEntryCommandAsync("skycd.loans.return", Entry));
        Assert.Null(tabRequest);
        Assert.False(await features.ExecuteEntryCommandAsync("skycd.loans.history", Entry));
        Assert.NotNull(tabRequest);
        Assert.Equal("book", tabRequest.EntryId);
        Assert.Equal("skycd.loans.details", tabRequest.TabKey);

        var service = LoansTestHost.OpenService(repository);
        var active = Assert.Single(service.GetHistory("book"));
        var noActiveLoansShown = 0;
        Task ShowNoActiveLoans()
        {
            noActiveLoansShown++;
            return Task.CompletedTask;
        }

        Assert.False(await plugin.ReturnSelectedAsync(service, [media], () => Task.FromResult(false),
            ShowNoActiveLoans));
        Assert.True(Assert.Single(service.GetHistory("book")).IsActive);

        await service.EditAsync("book", active.Id, active.BorrowerId, new DateOnly(2024, 3, 2), null, "Updated");
        var updated = Assert.Single(service.GetHistory("book"));
        Assert.Equal(active.Id, updated.Id);
        Assert.Equal("2024-03-02", updated.LoanDate);
        Assert.Equal("Updated", updated.Note);
        Assert.True(await plugin.ReturnSelectedAsync(service, [media, unloanedMedia], () => Task.FromResult(true),
            ShowNoActiveLoans));
        Assert.Equal(0, noActiveLoansShown);
        Assert.All(loanActions, binding => Assert.False(CatalogFeatureExtensionManager.CanExecute(binding.Command, [media])));
        var returnedEntry = Entry with { Properties = new SkyCD.SDK.Properties.PropertiesCollection(repository.Get(Entry.Id)!.Properties) };
        Assert.Empty(features.GetDecorations([returnedEntry]));
        Assert.Null(column.SelectValue(returnedEntry));

        var history = Assert.Single(service.GetHistory("book"));
        Assert.False(history.IsActive);
        Assert.False(await plugin.ReturnSelectedAsync(service, [media],
            () => throw new InvalidOperationException("Confirmation should only be shown for active loans."),
            ShowNoActiveLoans));
        Assert.Equal(1, noActiveLoansShown);
    }

    [Theory]
    [InlineData(CatalogItemKind.File, false)]
    [InlineData(CatalogItemKind.Folder, false)]
    [InlineData(CatalogItemKind.NetworkFolder, false)]
    [InlineData(CatalogItemKind.NetworkResource, false)]
    [InlineData(CatalogItemKind.Media, true)]
    public void LendToolbarCommandRequiresEverySelectedEntryToBeLendable(CatalogItemKind kind, bool expected)
    {
        var manager = new CatalogFeatureExtensionManager([new LoansPlugin(TestUserConfigurationService.Instance)]);
        var toolbar = Assert.Single(manager.GetToolbars());
        Assert.Equal(3, toolbar.Buttons.Count);
        var lend = Assert.Single(manager.GetToolbarCommands(toolbar.Id),
            binding => binding.Button.CommandId == "skycd.loans.lend").Command;
        var selection = new[] { Entry with { Kind = CatalogItemKind.Media }, Entry with { Kind = kind } };
        Assert.Equal(expected, CatalogFeatureExtensionManager.CanExecute(lend, selection));
        Assert.False(CatalogFeatureExtensionManager.CanExecute(lend, []));
    }

    [Fact]
    public void ContextMenuContributionsKeepTheLoansSubmenuAndExposeLegacyImport()
    {
        var plugin = new LoansPlugin(TestUserConfigurationService.Instance);

        var import = Assert.Single(plugin.GetMenuContributions());
        Assert.Equal("skycd.loans.importLegacy", import.CommandId);
        Assert.Equal("Tools", import.Location);
        var contributions = plugin.GetContextMenuContributions().OrderBy(item => item.Order).ToArray();
        Assert.All(contributions, contribution => Assert.Equal("Loans", contribution.Location));
        Assert.Equal(
            ["skycd.loans.lend", "skycd.loans.return", "skycd.loans.edit", "skycd.loans.history",
                "skycd.loans.contacts"],
            contributions.Select(contribution => contribution.CommandId));
    }

    private static CblDatabase OpenDatabase(string directory) =>
        new("loans-gating", new DatabaseConfiguration { Directory = directory });

    private static CatalogDocumentRepository OpenCatalog(CblDatabase database)
    {
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        return repository;
    }

    private static OpenCatalogState CreateProvider(CatalogDocumentRepository repository)
    {
        var state = new OpenCatalogState { Path = "test-catalog" };
        state.Attach(repository);
        return state;
    }
}
