namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// Runs a test with the English app.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
internal sealed class EnglishAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest) => Use(AppLanguages.ENGLISH);

    public override void After(MethodInfo methodUnderTest) => Use(AppLanguages.GERMAN);

    private static void Use(string language) =>
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
}
