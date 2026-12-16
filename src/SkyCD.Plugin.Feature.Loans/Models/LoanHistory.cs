using System.Collections.Generic;

namespace SkyCD.Plugin.Feature.Loans.Models;

internal sealed record LoanHistory(List<LoanDocument> Loans, Dictionary<string, LoanDetails> Private)
{
    internal const string PrivateField = "private";
}
