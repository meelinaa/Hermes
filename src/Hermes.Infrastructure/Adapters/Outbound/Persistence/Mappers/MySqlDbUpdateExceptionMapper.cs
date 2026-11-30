using Hermes.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Mappers;

/// <summary>
/// Maps common MySQL errors from EF <see cref="DbUpdateException"/> to exceptions of the domain.
/// </summary>
internal static class MySqlDbUpdateExceptionMapper
{
    /// <summary>Unique index on <c>users.Email</c>; the only duplicate-key violation that is mapped.</summary>
    internal const string USER_EMAIL_UNIQUE_INDEX = "IX_users_Email";

    private const int MYSQL_DUPLICATE_KEY = 1062;
    private const int MYSQL_FOREIGN_KEY_VIOLATION = 1452;

    /// <summary>
    /// Maps known MySQL errors; otherwise returns null.
    /// Duplicate-key errors are only mapped for <see cref="USER_EMAIL_UNIQUE_INDEX"/>. Violations of other unique
    /// indexes (e.g. the digest slot reservation) return null so the original <see cref="DbUpdateException"/>
    /// reaches the repository that owns the index.
    /// </summary>
    /// <param name="exception">The exception from EF.</param>
    /// <returns>The exception of the domain, or null if the error is unknown.</returns>
    public static DomainException? Map(DbUpdateException exception) => exception.InnerException switch
    {
        MySqlException { Number: MYSQL_FOREIGN_KEY_VIOLATION } => new UserNotFoundException("The user does not exist."),
        MySqlException { Number: MYSQL_DUPLICATE_KEY } mySql when IsUserEmailViolation(mySql.Message) => new EmailAlreadyExistsException(),
        _ => null
    };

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
