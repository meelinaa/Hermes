using System.Text.RegularExpressions;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Tests that the READMEs and other documents still match the project (L26).
/// </summary>
public sealed class DocumentationTests
{
    private static readonly string[] _documents = ["README.md", .. RepositoryFiles.Find("*.md", "src", "docs")];

    [Fact]
    public void Links_Should_PointToExistingFiles()
    {
        List<(string Document, string Target)> links =
        [
            .. from document in _documents
               let textWithoutCode = Regex.Replace(RepositoryFiles.Read(document), "```.*?```", "", RegexOptions.Singleline)
               from link in Regex.Matches(textWithoutCode, """(?:\]\(|src="|href=")(?!#|[a-z]+:)([^)"#\s]+)""")
               select (document, Uri.UnescapeDataString(link.Groups[1].Value))
        ];

        Assert.NotEmpty(links);
        Assert.DoesNotContain(links, link => !RepositoryFiles.Exists(Path.Combine(Path.GetDirectoryName(link.Document)!, link.Target)));
    }

    /// <summary>
    /// Tests that links are not inside of code, like `[Name](file)`, because readers could not click on them.
    /// </summary>
    [Fact]
    public void Links_Should_NotBeCode() =>
        Assert.DoesNotContain(_documents, document => Regex.IsMatch(RepositoryFiles.Read(document), @"`\[[^\]`]+\]\("));

    [Fact]
    public void TestClasses_Should_Exist()
    {
        HashSet<string> existing =
        [
            .. from file in RepositoryFiles.Find("*Tests.cs", "tests")
               from definition in Regex.Matches(RepositoryFiles.Read(file), @"class (\w+Tests)\b")
               select definition.Groups[1].Value
        ];
        List<string> mentioned =
        [
            .. from document in _documents.Where(document => document.EndsWith("README.md", StringComparison.Ordinal))
               from name in Regex.Matches(RepositoryFiles.Read(document), @"`(\w+Tests)`")
               select name.Groups[1].Value
        ];

        Assert.NotEmpty(mentioned);
        Assert.Subset(existing, mentioned.ToHashSet());
    }
}
