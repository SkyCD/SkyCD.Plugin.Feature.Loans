using System;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Core.Storage;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;
using SkyCD.SDK.Extensions;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Feature.Loans.Tests;

internal static class LoansTestHost
{
    internal static CatalogLoanService OpenService(CatalogDocumentRepository repository)
    {
        var state = new OpenCatalogState();
        state.Attach(repository);
        return new CatalogLoanService(new TestCatalog(state), CreateStorage(repository));
    }

    internal static LoansPlugin CreatePlugin(OpenCatalogState state) =>
        new(TestUserInterfaceService.Instance, catalog: new TestCatalog(state),
            storage: CreateStorage(state.Repository!));

    private static IPluginDatabaseService CreateStorage(CatalogDocumentRepository repository) =>
        new AppPluginStorageApi(repository.Collection.Database, LoansPlugin.PluginId);

    private sealed class TestCatalog(OpenCatalogState state) : ICatalogCollection
    {
        public event EventHandler<ICatalog>? Changed { add { } remove { } }
        public ICatalog Active => new TestCatalogRepository(state);
        public ICatalog? FindById(string id) => id == Active.Id ? Active : null;
        public Type ElementType => typeof(ICatalog);
        public Expression Expression => throw new NotSupportedException();
        public IQueryProvider Provider => throw new NotSupportedException();
        public IEnumerator<ICatalog> GetEnumerator() => ((IEnumerable<ICatalog>)new[] { Active }).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public ICatalog CreateTemporary() => throw new NotSupportedException();

        private static CatalogItem Project(SkyCD.Documents.CatalogDocument entry) =>
            new(entry.Id, entry.Name, CatalogItemKind.Media) { Properties = new SkyCD.SDK.Properties.PropertiesCollection(entry.Properties) };

        private sealed class TestCatalogRepository(OpenCatalogState state) : ICatalog, ICatalogItemsCollection
        {
            public string Id => state.Path ?? string.Empty;
            public ICatalogItemsCollection Items => this;
            public event EventHandler<CatalogItem>? Changed { add { } remove { } }
            public SkyCD.SDK.Properties.PropertiesCollection Properties { get; } = new();
            public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Type ElementType => typeof(CatalogItem);
            public Expression Expression => QueryDocuments().Expression;
            public IQueryProvider Provider => QueryDocuments().Provider;
            public IEnumerator<CatalogItem> GetEnumerator() => QueryDocuments().GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            public IQueryable<CatalogItem> QueryDocuments() =>
                new TestQuery((state.Repository?.GetAll() ?? []).Select(Project).AsQueryable(), state.Repository!);

            public Task<CatalogItem?> GetDocumentAsync(string id, CancellationToken cancellationToken = default) =>
                Task.FromResult(state.Repository?.Get(id) is { } entry ? Project(entry) : null);

            public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
                CancellationToken cancellationToken = default) => throw new NotSupportedException();

            public Task UpsertAsync(ICatalogMediaToken token, CatalogItem record,
                CancellationToken cancellationToken = default) => throw new NotSupportedException();

            public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
                CancellationToken cancellationToken = default) => throw new NotSupportedException();

            public void Dispose()
            {
            }
        }
    }

    private sealed class TestQuery(IQueryable<CatalogItem> records, CatalogDocumentRepository repository)
        : IQueryable<CatalogItem>, IQueryProvider
    {
        public Type ElementType => typeof(CatalogItem);

        public Expression Expression => records.Expression;

        public IQueryProvider Provider => this;

        public IEnumerator<CatalogItem> GetEnumerator() => records.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public IQueryable CreateQuery(Expression expression) =>
            Wrap(records.Provider.CreateQuery(expression));

        public IQueryable<T> CreateQuery<T>(Expression expression) =>
            (IQueryable<T>)Wrap(records.Provider.CreateQuery<T>(expression));

        private IQueryable Wrap(IQueryable query) =>
            query is IQueryable<CatalogItem> items ? new TestQuery(items, repository) : query;

        public object? Execute(Expression expression)
        {
            if (expression is not MethodCallExpression call ||
                call.Method.DeclaringType != typeof(CatalogQueryExtensions) ||
                call.Method.Name != nameof(CatalogQueryExtensions.ExecuteUpdateAsync) ||
                call.Arguments[1] is not ConstantExpression
                {
                    Value: (Expression<Func<CatalogItem, object?>> Property, object? Value)[] assignments
                })
            {
                return records.Provider.Execute(expression);
            }

            var matches = records.Provider.CreateQuery<CatalogItem>(call.Arguments[0]).ToArray();
            foreach (var record in matches)
            {
                var document = repository.Get(record.Id)!;
                var properties = new PropertiesCollection(document.Properties);
                foreach (var (property, value) in assignments)
                {
                    var selector = (MethodCallExpression)property.Body;
                    var name = Expression.Lambda<Func<string>>(selector.Arguments[0]).Compile()();
                    properties[name] = value is JsonElement { ValueKind: JsonValueKind.Object } json
                        ? new MutableDictionaryObject(json.GetRawText()).ToDictionary()
                        : value;
                }

                repository.Save(document.Id, document.WithProperties(properties));
            }

            return Task.FromResult(matches.Length);
        }

        public TResult Execute<TResult>(Expression expression) => (TResult)Execute(expression)!;
    }
}
