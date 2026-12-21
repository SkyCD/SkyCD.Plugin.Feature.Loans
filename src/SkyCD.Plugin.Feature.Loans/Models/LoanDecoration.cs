using System;
using SkyCD.SDK.UI.Catalog.Decorations;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Feature.Loans.Models;

internal sealed class LoanDecoration(
    Func<CatalogItem, LoanDocument?> getActiveLoan,
    CatalogLoanService service,
    Func<string, string> getText) : ICatalogItemDecoration
{
    private LoanDocument? loan;
    private readonly DateOnly today = DateOnly.FromDateTime(DateTime.Today);

    public bool IsSupported(CatalogItem entry)
    {
        loan = getActiveLoan(entry);
        return loan is not null;
    }

    public string? BadgeText => getText(Attention ? LoansKeys.LoanOverdueBadge : LoansKeys.LoanBadge);
    public string? BadgeIcon => "↗";
    public string? Tooltip => loan is null ? null : service.GetBorrowerName(loan);
    public bool Attention => loan?.IsOverdue(today) == true;
}
