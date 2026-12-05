namespace Hermes.Application.DTOs.Authenticator;

/// <summary>
/// New recovery codes. Each one works once instead of a code from the app. They are only shown this one time.
/// </summary>
/// <param name="RecoveryCodes">The codes, e.g. "ABCD-EFGH-IJKL-MNOP".</param>
public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);
