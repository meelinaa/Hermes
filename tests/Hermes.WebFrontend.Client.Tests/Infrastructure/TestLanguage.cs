namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// The tests expect German texts, also on a computer with another language, e.g. in the CI workflow.
/// </summary>
internal static class TestLanguage
{
    [ModuleInitializer]
    internal static void UseGerman()
    {
        CultureInfo german = CultureInfo.GetCultureInfo(AppLanguages.GERMAN);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = german;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = german;
    }
}
