using FluentResults;
using Hermes.Application.DTOs.Login;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Services;

namespace Hermes.Application.Services.Users;

/// <summary>
/// Service implementation for registering, signing in, and everything that needs the password: changing the email address
/// or the password, and deleting the account.
/// Adheres to ISP by depending on segregated <see cref="IUserStore"/> and <see cref="IUserAuthStore"/> ports.
/// </summary>
public sealed class UserAuthenticationService(
    IUserStore userStore,
    IUserAuthStore authStore,
    IPasswordHasher passwordHasher) : IUserAuthenticationService
{
    /// <summary>
    /// Registers a new user account with cryptographic password hashing and persists it in the database.
    /// </summary>
    /// <param name="request">The registration request details containing username, email, and plain password.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A result containing the user scope DTO upon success, or validation/persistence errors on failure.</returns>
    public async Task<Result<UserScopeDto>> RegisterUserAsync(RegisterUserRequestDto request, CancellationToken cancellationToken = default)
    {
        if (request is null)
            return Result.Fail(new ValidationError("Request cannot be null."));

        if (string.IsNullOrWhiteSpace(request.Name))
            return Result.Fail(new ValidationError("User name is required."));

        if (string.IsNullOrWhiteSpace(request.Email))
            return Result.Fail(new ValidationError("User email is required."));

        Email email;
        try
        {
            email = Email.ParseNew(request.Email);
        }
        catch (InvalidEmailException ex)
        {
            return Result.Fail(new ValidationError(ex.Message));
        }

        UserScopeDto? existing = await userStore.GetUserByEmailAsync(email.Value, cancellationToken);
        if (existing is not null)
            return Result.Fail(new DuplicateEmailError(email.Value));

        string passwordHash = passwordHasher.HashPassword(request.Password);

        User user = User.Create(request.Name, email, passwordHash);
        if (request.TimeZone is not null)
        {
            if (!UserTimeZone.TryFind(request.TimeZone, out _))
                return Result.Fail(new ValidationError($"Unknown time zone '{request.TimeZone}'."));
            user.ChangeTimeZone(request.TimeZone);
        }

        await userStore.SetUserAsync(user, cancellationToken);
        if (user.Id.Value <= 0)
            return Result.Fail(new ValidationError("Failed to create user."));

        UserScopeDto userScope = new()
        {
            Name = user.Name,
            Email = user.Email.Value,
            UserId = user.Id.Value,
            IsEmailVerified = false,
            TimeZoneId = user.TimeZoneId,
        };
        return Result.Ok(userScope);
    }

    /// <summary>
    /// Authenticates a user by email address and validates the supplied password against the stored cryptographic hash.
    /// Names cannot be used to sign in, because several users can have the same one.
    /// </summary>
    /// <param name="email">The user's email address.</param>
    /// <param name="password">The plain-text password to verify.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A result containing the user if credentials are valid, or an error if invalid.</returns>
    public async Task<Result<LoginResultDto>> LoginAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return Result.Fail(new ValidationError("Email is required."));
        if (string.IsNullOrEmpty(password))
            return Result.Fail(new ValidationError("Password is required."));

        User? user = await authStore.GetUserEntityForAuthenticationByEmailAsync(email.Trim(), cancellationToken);
        if (user is null || string.IsNullOrEmpty(user.PasswordHash))
        {
            // Takes as long as checking a password, so the response time does not reveal which addresses have an account.
            passwordHasher.HashPassword(password);
            return Result.Fail(new InvalidCredentialsError());
        }

        if (!IsPassword(user, password))
            return Result.Fail(new InvalidCredentialsError());

        if (passwordHasher.NeedsRehash(user.PasswordHash))
        {
            await authStore.ReplacePasswordHashAsync(
                user.Id, user.PasswordHash, passwordHasher.HashPassword(password), cancellationToken);
        }

        return Result.Ok(new LoginResultDto(user.Id, user.Email.Value, user.Name, user.PasswordVersion));
    }

    /// <summary>
    /// Updates user account details including name, email, and password. A new password ends all sessions.
    /// Changing the email address or the password needs the current password (M27). Both are needed to sign in, so somebody
    /// else, e.g. at an unlocked computer, could otherwise lock the user out. If somebody sets a new password in the
    /// meantime, nothing is saved (M30).
    /// </summary>
    /// <param name="userId">The unique identifier of the user to update.</param>
    /// <param name="name">The new display name.</param>
    /// <param name="email">The new primary email address.</param>
    /// <param name="newPasswordPlain">Optional new plain password. Like everywhere else, spaces at the start and end are part of it.</param>
    /// <param name="currentPasswordPlain">The current plain password, required for a new email address or password.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A result indicating success or detailing validation/authentication failures.</returns>
    public async Task<Result> UpdateUserAsync(int userId, string name, string email, string? newPasswordPlain, string? currentPasswordPlain = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result.Fail(new ValidationError("Name is required."));
        if (string.IsNullOrWhiteSpace(email))
            return Result.Fail(new ValidationError("Email is required."));

        UserId uid = new UserId(userId);
        User? existing = await userStore.GetUserForUpdateAsync(uid, cancellationToken);
        if (existing is null)
            return Result.Fail(new UserNotFoundError(userId));

        Email newEmail;
        try
        {
            newEmail = Email.Parse(email);

            // Older accounts can keep an address that new ones cannot use.
            if (newEmail != existing.Email)
                newEmail = Email.ParseNew(email);
        }
        catch (InvalidEmailException ex)
        {
            return Result.Fail(new ValidationError(ex.Message));
        }

        bool passwordChanged = !string.IsNullOrEmpty(newPasswordPlain);
        if (!passwordChanged && newEmail == existing.Email)
        {
            await userStore.RenameUserAsync(uid, name.Trim(), cancellationToken);
            return Result.Ok();
        }

        if (CheckCurrentPassword(existing, currentPasswordPlain) is { } error)
            return Result.Fail(error);

        existing.Rename(name);
        existing.ChangePrimaryEmail(newEmail);
        if (passwordChanged)
            existing.ReplacePasswordHash(passwordHasher.HashPassword(newPasswordPlain!));

        return await userStore.TryUpdateUserAsync(existing, cancellationToken)
            ? Result.Ok()
            : Result.Fail(await GetConflictErrorAsync(uid, cancellationToken));
    }

    /// <summary>
    /// Deletes the user and all their data, e.g. newsletters and sessions. This needs the current password (F12). Otherwise,
    /// a few seconds at an unlocked computer would be enough. If somebody sets a new password in the meantime, nothing is
    /// deleted (M30).
    /// </summary>
    /// <param name="userId">The user to delete.</param>
    /// <param name="currentPassword">The user's current password.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A result indicating success, or why the user was not deleted.</returns>
    public async Task<Result> DeleteUserAsync(int userId, string currentPassword, CancellationToken cancellationToken = default)
    {
        UserId id = new(userId);
        User? user = await userStore.GetUserEntityByIdAsync(id, cancellationToken);
        if (user is null)
            return Result.Fail(new UserNotFoundError(userId));

        if (CheckCurrentPassword(user, currentPassword) is { } error)
            return Result.Fail(error);

        return await userStore.TryDeleteUserAsync(id, user.PasswordVersion, cancellationToken)
            ? Result.Ok()
            : Result.Fail(await GetConflictErrorAsync(id, cancellationToken));
    }

    /// <returns>
    /// Why nothing was changed, although the password was correct when it was checked: in the meantime, the user has been
    /// deleted or has a new password.
    /// </returns>
    private async Task<DomainError> GetConflictErrorAsync(UserId userId, CancellationToken cancellationToken) =>
        await userStore.GetUserByIdAsync(userId, cancellationToken) is null
            ? new UserNotFoundError(userId.Value)
            : new InvalidCurrentPasswordError();

    /// <returns>The error, or <see langword="null"/> if the password is correct.</returns>
    private DomainError? CheckCurrentPassword(User user, string? password)
    {
        if (string.IsNullOrEmpty(password))
            return new ValidationError("The current password is required.");

        return IsPassword(user, password) ? null : new InvalidCurrentPasswordError();
    }

    /// <returns>Whether this is the user's password. No password matches an invalid hash.</returns>
    private bool IsPassword(User user, string password)
    {
        try
        {
            return passwordHasher.VerifyPassword(password, user.PasswordHash);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
