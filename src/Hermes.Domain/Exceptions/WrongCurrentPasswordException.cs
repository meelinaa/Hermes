namespace Hermes.Domain.Exceptions;

/// <summary>Raised when a profile password change is rejected because the supplied current password does not match.</summary>
public sealed class WrongCurrentPasswordException : DomainException
{
    public WrongCurrentPasswordException()
        : base("Das eingegebene aktuelle Passwort ist nicht korrekt.")
    {
    }

    public WrongCurrentPasswordException(string message)
        : base(message)
    {
    }
}
