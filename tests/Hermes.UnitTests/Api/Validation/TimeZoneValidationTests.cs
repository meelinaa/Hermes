using FluentValidation.TestHelper;
using Hermes.Api.Validators.Auth;
using Hermes.Api.Validators.Users;
using Hermes.Application.DTOs.User;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

/// <summary>
/// Time zones when registering and when changing them: only IANA names, and optional when registering.
/// </summary>
public sealed class TimeZoneValidationTests
{
    [Theory]
    [InlineData("Europe/Berlin", true)]
    [InlineData("America/New_York", true)]
    [InlineData("W. Europe Standard Time", false)]
    [InlineData("Europe/Atlantis", false)]
    [InlineData("", false)]
    public void ChangeRequest_Should_OnlyAcceptKnownIanaNames(string timeZone, bool isValid)
    {
        TestValidationResult<UserTimeZoneRequestDto> result = new UserTimeZoneRequestValidator().TestValidate(new UserTimeZoneRequestDto { TimeZone = timeZone });

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Europe/Berlin", true)]
    [InlineData("W. Europe Standard Time", false)]
    [InlineData("", false)]
    public void Registration_Should_AcceptNoTimeZone_OrAKnownOne(string? timeZone, bool isValid)
    {
        RegisterUserRequestDto request = new() { Name = "Erika", Email = "erika@example.com", Password = "ValidPassword", TimeZone = timeZone };

        TestValidationResult<RegisterUserRequestDto> result = new RegisterUserRequestValidator().TestValidate(request);

        Assert.Equal(isValid, result.IsValid);
        if (!isValid)
            result.ShouldHaveValidationErrorFor(dto => dto.TimeZone);
    }
}
