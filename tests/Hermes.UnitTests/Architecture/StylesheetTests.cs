using System.Text.RegularExpressions;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies the stylesheets of the frontend. Styles in "Name.razor.css" only apply to the elements in "Name.razor". They do
/// not apply to the elements of other components that it uses.
/// </summary>
public sealed partial class StylesheetTests
{
    private const string CLIENT = "Hermes.WebFrontend.Client";
    private const string WEBSITE = "Hermes.WebFrontend";

    private static readonly Dictionary<string, string> _components = RepositoryFiles.ReadAll(CLIENT, ".razor");

    /// <summary>The classes in the stylesheet of each component.</summary>
    private static readonly Dictionary<string, HashSet<string>> _componentClasses =
        RepositoryFiles.ReadAll(CLIENT, ".razor.css").ToDictionary(file => file.Key, file => FindClasses(file.Value, inDarkDesign: true));

    private static readonly Dictionary<string, string> _globalStylesheets = RepositoryFiles.ReadAll(WEBSITE, ".css");

    /// <summary>
    /// Tests that the styles of a class also apply in all other components that use it (F26). The styles of the toolbar for
    /// newsletters stayed in another component when it was moved, so it looked broken. Global rules only for the dark design
    /// are not enough.
    /// </summary>
    [Fact]
    public void Components_Should_HaveStylesForTheirClasses()
    {
        HashSet<string> globalClasses = [.. _globalStylesheets.Values.SelectMany(css => FindClasses(css, inDarkDesign: false))];
        HashSet<string> otherClasses = [.. _componentClasses.Values.SelectMany(classes => classes).Except(globalClasses)];

        IEnumerable<string> missing =
            from component in _components
            let ownClasses = _componentClasses.GetValueOrDefault(component.Key + ".css", [])
            from name in otherClasses.Except(ownClasses)
            where IsUsed(name, component.Value)
            select $"{component.Key}: {name}";

        AssertEmpty(missing);
    }

    /// <summary>
    /// Tests that stylesheets contain no unused classes, e.g. old copies of styles that are in another component now.
    /// </summary>
    [Fact]
    public void Stylesheets_Should_OnlyContainUsedClasses()
    {
        string code = string.Join('\n',
            from project in new[] { CLIENT, WEBSITE }
            from ending in new[] { ".cs", ".js" }
            from file in RepositoryFiles.ReadAll(project, ending)
            select file.Value);
        string everything = string.Join('\n', [code, .. _components.Values, .. RepositoryFiles.ReadAll(WEBSITE, ".razor").Values]);

        IEnumerable<string> unusedInComponents =
            from stylesheet in _componentClasses
            from name in stylesheet.Value
            where !IsUsed(name, _components[Path.ChangeExtension(stylesheet.Key, null)]) && !IsUsed(name, code)
            select $"{stylesheet.Key}: {name}";
        IEnumerable<string> unused =
            from stylesheet in _globalStylesheets
            from name in FindClasses(stylesheet.Value, inDarkDesign: true)
            where !IsUsed(name, everything)
            select $"{stylesheet.Key}: {name}";

        AssertEmpty(unusedInComponents.Concat(unused));
    }

    /// <summary>Shows all problems if the test fails.</summary>
    private static void AssertEmpty(IEnumerable<string> problems) => Assert.Equal("", string.Join(Environment.NewLine, problems));

    /// <summary>
    /// Also finds names whose end is only known later, e.g. "toast-item--error" for "toast-item--@level".
    /// </summary>
    private static bool IsUsed(string name, string text) =>
        Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(name)}(?![\w-])")
        || (name.IndexOf("--", StringComparison.Ordinal) is > 0 and int index && text.Contains(name[..(index + 2)] + "@", StringComparison.Ordinal));

    private static HashSet<string> FindClasses(string css, bool inDarkDesign) =>
    [
        .. Selectors().Matches(Comments().Replace(css, ""))
            .SelectMany(match => match.Groups[1].Value.Split(','))
            .Where(selector => inDarkDesign || !selector.Contains("[data-theme", StringComparison.Ordinal))
            .SelectMany(selector => Classes().Matches(selector))
            .Select(match => match.Groups[1].Value)
    ];

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"([^{}]+)\{")]
    private static partial Regex Selectors();

    [GeneratedRegex(@"\.([A-Za-z_][\w-]*)")]
    private static partial Regex Classes();
}
