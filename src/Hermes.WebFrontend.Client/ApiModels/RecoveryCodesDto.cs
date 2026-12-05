namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>New recovery codes, which are only shown once.</summary>
/// <param name="RecoveryCodes">The codes, e.g. "ABCD-EFGH-IJKL-MNOP".</param>
public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);
