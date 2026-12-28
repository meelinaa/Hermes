namespace Hermes.Application.Errors.Users;

/// <summary>
/// Error representing a failure to locate a user by identifier or email.
/// Maps to HTTP 404 Not Found.
/// </summary>
public sealed class UserNotFoundError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UserNotFoundError"/> class for an identifier.
    /// </summary>
    /// <param name="userId">The missing user identifier.</param>
    public UserNotFoundError(int userId)
        : base($"User with id '{userId}' not found.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UserNotFoundError"/> class for an email address.
    /// </summary>
    /// <param name="email">The address that no user has.</param>
    public UserNotFoundError(string email)
        : base($"User with email '{email}' not found.")
    {
    }
}
