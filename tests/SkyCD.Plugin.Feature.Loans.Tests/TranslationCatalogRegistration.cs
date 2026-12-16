using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Tests;

/// <summary>
/// Local copy of the catalog registration step. The published localization package stopped shipping it
/// and the host keeps its own version internal, so the suite publishes the plugin catalogs itself.
/// </summary>
internal static class TranslationCatalogRegistration
{
    internal static void Register(
        ILocalizationService localizer, string namespaceName, IReadOnlyList<EmbeddedTranslationCatalog> catalogs)
    {
        var registered = catalogs.ToArray();
        localizer.Register(namespaceName, culture =>
        {
            var documents = registered.Select(catalog => catalog.GetCatalog(culture)).OfType<string>().ToArray();
            return documents.Length == 0 ? null : string.Join("\n", documents);
        });
    }
}
