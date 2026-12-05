namespace Hermes.UnitTests.Application.Errors;

public sealed class DomainErrorsTests
{
    [Fact]
    public void DuplicateEmailError_Should_Contain_Formatted_Message()
    {
        DuplicateEmailError error = new DuplicateEmailError("user@test.com");
        Assert.Contains("user@test.com", error.Message);
    }

    [Fact]
    public void UserNotFoundError_WithId_Should_Contain_UserId()
    {
        UserNotFoundError error = new UserNotFoundError(42);
        Assert.Contains("42", error.Message);
    }

    [Fact]
    public void UserNotFoundError_WithEmail_Should_Contain_Email()
    {
        UserNotFoundError error = new UserNotFoundError("alice@test.com");
        Assert.Contains("alice@test.com", error.Message);
    }

    [Fact]
    public void InvalidCurrentPasswordError_Should_Have_StandardMessage()
    {
        InvalidCurrentPasswordError error = new InvalidCurrentPasswordError();
        Assert.Equal("Current password verification failed.", error.Message);
    }

    [Fact]
    public void InvalidCredentialsError_Should_Have_StandardMessage()
    {
        InvalidCredentialsError error = new InvalidCredentialsError();
        Assert.Equal("Invalid login or password.", error.Message);
    }

    [Fact]
    public void TokenCompromisedError_Should_Preserve_Message()
    {
        TokenCompromisedError error = new TokenCompromisedError("Replay detected");
        Assert.Equal("Replay detected", error.Message);
    }
}
