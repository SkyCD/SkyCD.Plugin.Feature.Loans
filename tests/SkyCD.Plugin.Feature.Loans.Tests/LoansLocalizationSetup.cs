using SkyCD.TestSupport;
using SkyCD.SDK.Localization;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Tests;

internal static class LoansLocalizationSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        TestCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestUserConfigurationService.Instance, registry: registry)));
}

/// <summary>
/// Test-side replica of the host's internal SkyCD.Core TranslationCatalogRegistration, which the
/// SkyCD.UI.Localization 0.1.0-alpha.6 package no longer publishes.
/// </summary>
internal static class TestCatalogRegistration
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