using System;
using System.Threading.Tasks;
using SkyCD.Core.Storage;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Feature.Loans.Tests;

internal static class LoansTestHost
{
    internal static CatalogLoanService OpenService(CatalogDocumentRepository repository)
    {
        var state = new OpenCatalogState();
        state.Attach(repository);
        return new CatalogLoanService(CreateCatalog(state), CreateStorage(repository));
    }

    internal static async Task<LoansPlugin> ActivatePluginAsync(OpenCatalogState state)
    {
        var plugin = new LoansPlugin(TestUserConfigurationService.Instance, catalog: CreateCatalog(state),
            storage: CreateStorage(state.Repository!));
        await plugin.ActivateAsync();
        return plugin;
    }

    private static ICatalogService CreateCatalog(OpenCatalogState state) =>
        new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw new InvalidOperationException("The test catalog failed.", exception))
            .ForPlugin("skycd.loans");

    private static IPluginDatabaseService CreateStorage(CatalogDocumentRepository repository) =>
        new AppPluginStorageApi(repository.Collection.Database, "skycd.loans");
}
