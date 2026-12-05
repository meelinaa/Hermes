namespace Hermes.UnitTests.Infrastructure.Persistence.Sql;

/// <summary>
/// Tests the SQL statements in the .sql files (<see cref="SqlStatements"/>). They need no database.
/// </summary>
public sealed class SqlStatementsTests
{
    /// <summary>
    /// Tests that each .sql file is part of the assembly and has a field with its name. Otherwise, a missing file would only
    /// fail when its query runs.
    /// </summary>
    [Fact]
    public void Files_Should_EachHaveAField()
    {
        // Arrange
        string[] files =
        [
            .. RepositoryFiles.Find("*.sql", "src/Hermes.Infrastructure")
                .Select(file => Path.GetFileNameWithoutExtension(file))
                .Order(StringComparer.Ordinal),
        ];

        // Act
        FieldInfo[] fields = typeof(SqlStatements).GetFields(BindingFlags.Public | BindingFlags.Static);

        // Assert
        Assert.Equal(files, fields.Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.All(fields, field => Assert.StartsWith("/* ", (string)field.GetValue(null)!, StringComparison.Ordinal));
    }

    /// <summary>
    /// Tests that EF can extend the statements, e.g. with paging. EF puts them into a subquery, which only works because it
    /// skips the comment at the start and finds SELECT.
    /// </summary>
    [Fact]
    public void Statements_Should_AllowEfToExtendThem()
    {
        // Arrange
        using HermesDbContext db = UnconnectedDatabase.Create();

        // Act
        string newsletters = db.NewsletterSubscriptions
            .FromSqlRaw(
                SqlStatements.SelectFilteredNewslettersOfUser,
                new MySqlParameter("userId", 1),
                new MySqlParameter("category", DBNull.Value),
                new MySqlParameter("keywordPattern", "%KI%"))
            .OrderBy(newsletter => newsletter.Id)
            .Skip(10)
            .Take(5)
            .ToQueryString();
        string user = db.Users
            .FromSqlRaw(SqlStatements.SelectUserForUpdate, new MySqlParameter("userId", 1))
            .Take(2)
            .ToQueryString();

        // Assert
        Assert.Contains("JSON_SEARCH", newsletters, StringComparison.Ordinal);
        Assert.Contains("LIMIT", newsletters, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", user, StringComparison.Ordinal);
    }
}
