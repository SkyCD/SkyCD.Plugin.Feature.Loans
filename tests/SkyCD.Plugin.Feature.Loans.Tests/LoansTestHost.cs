using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Storage;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Feature.Loans.Tests;

internal static class LoansTestHost
{
    internal static CatalogLoanService OpenService(CatalogDocumentRepository repository, string? path = null)
    {
        var state = new OpenCatalogState { Path = path };
        state.Attach(repository);
        return new CatalogLoanService(new TestCatalog(state), CreateStorage(repository));
    }

    internal static LoansPlugin CreatePlugin(OpenCatalogState state) =>
        new(TestUserConfigurationService.Instance, catalog: new TestCatalog(state),
            storage: CreateStorage(state.Repository!));

    internal static IPluginDatabaseService CreateStorage(CatalogDocumentRepository repository) =>
        new AppPluginStorageApi(repository.Collection.Database, LoansPlugin.PluginId);

    private sealed class TestCatalog(OpenCatalogState state) : ICatalogService
    {
        public string? OpenedCatalogPath => state.Path;

        public IQueryable<CatalogRecord> QueryDocuments() =>
            (state.Repository?.GetAll() ?? []).Select(entry =>
                new CatalogRecord(entry.Id, entry.Name, CatalogRecordKind.Media) { Properties = entry.Properties })
                .AsQueryable();

        public Task<ICatalogItemProperty?> OpenItemPropertyAsync(string entryId, string name,
            CancellationToken cancellationToken = default)
        {
            var key = CatalogItemPropertyKey.ForPlugin(LoansPlugin.PluginId, name);
            return Task.FromResult<ICatalogItemProperty?>(state.Repository?.Get(entryId) is { } entry
                ? new ItemProperty(state.Repository, entryId, key, entry.Properties.GetValueOrDefault(key) as string)
                : null);
        }

        public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ItemProperty(CatalogDocumentRepository repository, string id, string key,
        string? value) : ICatalogItemProperty
    {
        public string? Value => value;

        public Task<bool> TrySetAsync(string? next, CancellationToken cancellationToken = default)
        {
            var entry = repository.Get(id);
            if (entry is null || !Equals(entry.Properties.GetValueOrDefault(key), value))
            {
                return Task.FromResult(false);
            }

            var properties = new PropertiesCollection(entry.Properties) { [key] = next };
            repository.Save(id, entry.WithProperties(properties));
            return Task.FromResult(true);
        }
    }
}
