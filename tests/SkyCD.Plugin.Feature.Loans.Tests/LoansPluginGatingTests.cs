using SkyCD.Testing;
using System;
using SkyCD.SDK.Database.Catalog.Items;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.SDK.UI.Catalog.Columns.Exceptions;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.UI.Menu;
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
        Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
        {
            ["Borrower"] = "Alice",
            ["LoanDate"] = "2024-03-01"
        }
    };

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
            Assert.Empty(new MenuExtensionManager([]).GetContextMenuContributions());
            Assert.Empty(features.GetEntryDetailsTabs(Entry));


            Assert.Equal("Alice", repository.Get("book")!.Properties["Borrower"]);
            Assert.Equal("2024-03-01", repository.Get("book")!.Properties["LoanDate"]);
        }

        using var reopened = OpenDatabase(workspace.Root);
        var loans = LoansTestHost.OpenService(OpenCatalog(reopened));
        Assert.Empty(loans.GetHistory("book"));
        Assert.Empty(loans.GetBorrowers());
    }

    [Fact]
    public async Task DecorationsPreserveLoanMetadataForEachSupportedItem()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var repository = OpenCatalog(database);
        repository.Save("normal", new CatalogDocument { Id = "normal", Name = "Normal" });
        repository.Save("overdue", new CatalogDocument { Id = "overdue", Name = "Overdue" });
        var service = LoansTestHost.OpenService(repository);
        var alice = service.CreateContact("Alice");
        var bob = service.CreateContact("Bob");
        var today = DateOnly.FromDateTime(DateTime.Today);
        await service.LendAsync("normal", alice.Id, today, null, null);
        await service.LendAsync("overdue", bob.Id, today.AddDays(-2), today.AddDays(-1), null);

        var features = new CatalogFeatureExtensionManager([LoansTestHost.CreatePlugin(CreateProvider(repository))]);
        CatalogItem Project(string id) => new(id, id, CatalogItemKind.Media)
        {
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(repository.Get(id)!.Properties)
        };

        var decorations = features.GetDecorations([Project("normal"), Project("overdue"), Entry]);

        Assert.Collection(decorations,
            normal =>
            {
                Assert.Equal("Alice", normal.Tooltip);
                Assert.False(normal.Attention);
                Assert.Equal("↗", normal.BadgeIcon);
            },
            overdue =>
            {
                Assert.Equal("Bob", overdue.Tooltip);
                Assert.True(overdue.Attention);
                Assert.Equal("↗", overdue.BadgeIcon);
            });
        Assert.NotEqual(decorations[0].BadgeText, decorations[1].BadgeText);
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
        var menus = new MenuExtensionManager([plugin]);
        var toolbar = Assert.Single(features.GetToolbars());
        var commands = toolbar.Buttons;
        var media = Entry with { Kind = CatalogItemKind.Media };
        var unloanedMedia = media with { Id = "unloaned" };
        var lend = Assert.Single(commands, binding => binding.CommandId == "skycd.loans.lend");
        var loanActions = commands.Where(binding => binding.CommandId != lend.CommandId).ToArray();
        Assert.Equal(2, loanActions.Length);
        Assert.True(await lend.IsEnabledAsync(new InMemoryCatalogRepository(), [media]));
        foreach (var binding in loanActions) Assert.False(await binding.IsEnabledAsync(new InMemoryCatalogRepository(), [media]));

        var seedService = LoansTestHost.OpenService(repository);
        var borrower = seedService.CreateContact("Alice");
        await seedService.LendAsync(Entry.Id, borrower.Id, new DateOnly(2024, 3, 1), null, null);

        foreach (var binding in loanActions)
        {
            Assert.True(await binding.IsEnabledAsync(new InMemoryCatalogRepository(), [media]));
            Assert.False(await binding.IsEnabledAsync(new InMemoryCatalogRepository(), [unloanedMedia]));
            Assert.False(await binding.IsEnabledAsync(new InMemoryCatalogRepository(), [media, unloanedMedia]));
        }
        var loanedEntry = Entry with { Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(repository.Get(Entry.Id)!.Properties) };
        var decoration = Assert.Single(features.GetDecorations([loanedEntry]));
        Assert.Equal("book", decoration.EntryId);
        Assert.False(decoration.Attention);
        Assert.Equal("Alice", decoration.Tooltip);

        var column = Assert.Single(features.GetDetailsColumns(), contribution => contribution.IsVisibleInDetails);
        Assert.Equal("Alice", column.GetValue(loanedEntry));
        Assert.Equal(5, Assert.Single(menus.GetContextMenuContributions()).Submenus.Count);

        var loansTab = Assert.Single(features.GetEntryDetailsTabs(loanedEntry));
        Assert.Equal("skycd.loans.details", loansTab.Key);
        Assert.EndsWith("Loans", loansTab.Title, StringComparison.Ordinal);

        var searchFields = features.GetDetailsColumns();
        Assert.Equal(4, searchFields.Count);
        var activeField = Assert.Single(searchFields, field => field.Key == "skycd.loans.active");
        Assert.True(activeField.BuildFilter(CatalogComparisonMethod.IsPresent, string.Empty).Compile()(loanedEntry));
        Assert.Equal([CatalogComparisonMethod.IsPresent, CatalogComparisonMethod.IsMissing], activeField.SupportedExpressions);
        Assert.Throws<UnsupportedCatalogComparisonException>(() => activeField.BuildFilter(CatalogComparisonMethod.Contains, "Alice"));
        var overdueField = Assert.Single(searchFields, field => field.Key == "skycd.loans.overdue");
        Assert.False(overdueField.BuildFilter(CatalogComparisonMethod.IsPresent, string.Empty).Compile()(loanedEntry));
        var borrowerField = Assert.Single(searchFields, field => field.Key == "skycd.loans.borrower");
        Assert.Equal("Alice", borrowerField.GetValue(loanedEntry));
        Assert.Contains(CatalogComparisonMethod.Contains, borrowerField.SupportedExpressions);
        Assert.True(borrowerField.BuildFilter(CatalogComparisonMethod.Contains, "ALI").Compile()(loanedEntry));

        var reEnabled = LoansTestHost.CreatePlugin(provider);
        var restored = new CatalogFeatureExtensionManager([reEnabled]);
        Assert.Single(restored.GetDecorations([loanedEntry]));
        Assert.Single(restored.GetDetailsColumns(), contribution => contribution.IsVisibleInDetails);

        EntryDetailsTabRequestEventArgs? tabRequest = null;
        features.DetailsTabRequested += (_, args) => tabRequest = args;

        await menus.GetContextMenuContribution("skycd.loans.return")!.ExecuteAsync(new InMemoryCatalogRepository(), [Entry]);
        Assert.Null(tabRequest);
        await menus.GetContextMenuContribution("skycd.loans.history")!.ExecuteAsync(new InMemoryCatalogRepository(), [Entry]);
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
        foreach (var binding in loanActions) Assert.False(await binding.IsEnabledAsync(new InMemoryCatalogRepository(), [media]));
        var returnedEntry = Entry with { Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(repository.Get(Entry.Id)!.Properties) };
        Assert.Empty(features.GetDecorations([returnedEntry]));
        Assert.Null(column.GetValue(returnedEntry));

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
    public async Task LendToolbarCommandRequiresEverySelectedEntryToBeLendable(CatalogItemKind kind, bool expected)
    {
        var plugin = new LoansPlugin(TestUserInterfaceService.Instance);
        var manager = new CatalogFeatureExtensionManager([plugin]);
        var toolbar = Assert.Single(manager.GetToolbars());
        Assert.Equal(3, toolbar.Buttons.Count);
        var lend = Assert.Single(toolbar.Buttons, button => button.CommandId == "skycd.loans.lend");
        var selection = new[] { Entry with { Kind = CatalogItemKind.Media }, Entry with { Kind = kind } };
        Assert.Equal(expected, await lend.IsEnabledAsync(new InMemoryCatalogRepository(), selection));
        Assert.False(await lend.IsEnabledAsync(new InMemoryCatalogRepository(), []));
    }

    [Fact]
    public void ContextMenuContributionsKeepTheLoansSubmenuAndLeaveMainMenuEmpty()
    {
        var plugin = new LoansPlugin(TestUserInterfaceService.Instance);

        Assert.Empty(plugin.MenuContributions);
        var parent = Assert.Single(plugin.ContextMenuContributions);
        var contributions = parent.Submenus;
        Assert.EndsWith("Loans", parent.Title, StringComparison.Ordinal);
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
