using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Catalog.Columns.Exceptions;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Feature.Loans.Models;

internal sealed class LoanPresenceColumn(string key, string title, bool overdue) : IDetailsColumn
{
    public string Key => key;
    public string Title => title;
    public int Order => 55;
    public bool IsVisibleInDetails => false;
    public IReadOnlyCollection<CatalogComparisonMethod> SupportedExpressions =>
        [CatalogComparisonMethod.IsPresent, CatalogComparisonMethod.IsMissing];
    public string? GetValue(CatalogItem item) => IsPresent(item) ? Title : null;

    public Expression<Func<CatalogItem, bool>> BuildFilter(CatalogComparisonMethod comparisonMethod, string searchTerm) =>
        comparisonMethod switch
        {
            CatalogComparisonMethod.IsPresent => item => IsPresent(item),
            CatalogComparisonMethod.IsMissing => item => !IsPresent(item),
            _ => throw new UnsupportedCatalogComparisonException(comparisonMethod)
        };

    private bool IsPresent(CatalogItem item) => LoansPlugin.GetActiveLoan(item) is { } loan &&
        (!overdue || loan.IsOverdue(DateOnly.FromDateTime(DateTime.Today)));
}
