using SkyCD.TestSupport;
using System.Runtime.CompilerServices;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Tests;

internal static class LoansLocalizationSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestUserConfigurationService.Instance, registry: registry)));
}
