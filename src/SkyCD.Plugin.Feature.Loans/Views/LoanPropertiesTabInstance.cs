using System;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Plugin.Feature.Loans.Views;

internal sealed class LoanPropertiesTabInstance(CatalogLoanService service, string entryId, Action invalidate,
    Func<Task> openContactsAsync) : ICatalogItemPropertiesTabInstance
{
    private LoanEditor? editor;

    public object Content => editor ??= new LoanEditor
    {
        DataContext = new LoanDialogViewModel(service, entryId, invalidate, openContactsAsync)
    };
}
