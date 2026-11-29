using FluentResults;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Mappers;

/// <summary>
/// Maps common MySQL error numbers from EF <see cref="DbUpdateException"/> into domain errors.
/// </summary>
internal static class MySqlDbUpdateExceptionMapper
{
    /// <summary>Unique index on <c>users.Email</c>; the only duplicate-key violation that maps to a domain error.</summary>
    internal const string USER_EMAIL_UNIQUE_INDEX = "IX_users_Email";

    private const int MYSQL_DUPLICATE_KEY = 1062;
    private const int MYSQL_FOREIGN_KEY_VIOLATION = 1452;

    /// <summary>
    /// Transforms known MySQL exception codes into domain errors; otherwise returns null.
    /// Duplicate-key errors are only mapped for <see cref="USER_EMAIL_UNIQUE_INDEX"/>. Violations of other unique
    /// indexes (e.g. the digest slot reservation) return null so the original <see cref="DbUpdateException"/>
    /// reaches the repository that owns the index.
    /// </summary>
    /// <param name="ex">The DbUpdateException to transform.</param>
    /// <returns>The mapped error or null if not recognized.</returns>
    public static IError? MapToError(DbUpdateException ex)
    {
        if (ex.InnerException is MySqlException mysql)
        {
            if (mysql.Number == MYSQL_FOREIGN_KEY_VIOLATION)
                return new Error("A related record was not found (foreign key constraint).");
            if (mysql.Number == MYSQL_DUPLICATE_KEY && IsUserEmailViolation(mysql.Message))
                return new Error("A unique constraint was violated.");
        }

        return null;
    }

    /// <summary>
    /// Returns true when a MySQL duplicate-key message refers to the user email index.
    /// MySQL 8 reports <c>Duplicate entry '…' for key 'users.IX_users_Email'</c>, MySQL 5.7 omits the table prefix;
    /// the key name always ends the message, so the duplicated value itself cannot cause a false match.
    /// </summary>
    /// <param name="mysqlMessage">The MySQL error message.</param>
    /// <returns><see langword="true"/> if the violated index is <see cref="USER_EMAIL_UNIQUE_INDEX"/>.</returns>
    internal static bool IsUserEmailViolation(string? mysqlMessage) =>
        mysqlMessage is not null
        && (mysqlMessage.EndsWith($"'users.{USER_EMAIL_UNIQUE_INDEX}'", StringComparison.OrdinalIgnoreCase)
            || mysqlMessage.EndsWith($"'{USER_EMAIL_UNIQUE_INDEX}'", StringComparison.OrdinalIgnoreCase));
}
