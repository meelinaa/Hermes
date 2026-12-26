namespace Hermes.WebFrontend.Client.Resources;

/// <summary>
/// The languages of the app. The website chooses one of them for each visitor: the one that they chose with the button in the
/// navigation, or the one of their browser. The texts are in Texts.resx (German) and Texts.en.resx.
/// </summary>
public static class AppLanguages
{
    public const string GERMAN = "de";
    public const string ENGLISH = "en";

    /// <summary>Gets all languages. The first one is for visitors who speak none of them.</summary>
    public static IReadOnlyList<string> All { get; } = [GERMAN, ENGLISH];

    /// <summary>Gets the language in which the texts are shown now.</summary>
    public static string Current => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == ENGLISH ? ENGLISH : GERMAN;
}
