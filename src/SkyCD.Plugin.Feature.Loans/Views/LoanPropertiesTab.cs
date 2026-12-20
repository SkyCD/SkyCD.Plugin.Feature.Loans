using System;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Plugin.Feature.Loans.Views;

internal sealed class LoanPropertiesTab(string key, string title, CatalogLoanService service, string entryId,
    Action invalidate, Func<Task> openContactsAsync) : ICatalogItemPropertiesTab
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public int Order => 10;
    public ICatalogItemPropertiesTabInstance CreateTab() => new LoanPropertiesTabInstance(service, entryId, invalidate, openContactsAsync);
}
