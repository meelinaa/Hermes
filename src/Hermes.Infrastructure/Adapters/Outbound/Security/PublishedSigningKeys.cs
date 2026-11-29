using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.Security;

/// <summary>
/// Recognizes signing keys that have been published in this repository. With such a key, anyone could sign their own tokens
/// and, for example, log in as any user.
/// </summary>
public static class PublishedSigningKeys
{
    /// <summary>
    /// SHA-256 hashes, so the keys are not repeated here.
    /// </summary>
    private static readonly HashSet<string> _hashes =
    [
        // Former values in .env.example and settings files
        "a0628b56dcca4aecb2f1be3ebd7e12fe56f1e99254746f6f9dbff66ed0883670",
        "00618ea3e7541107b9b15dc572f2ae044dd997ecb04e4d2b07e4b55bc3eef8e7",
        "dac69ae7fb0957a767ce73e37d2c4fe1da552559c052356c095535480cc60f61",

        // Former examples in the README
        "a13bf066493e729b796da0679ad46af35cf78173f47de990a8aff2b8b4c4731d",
        "5a89ad5efdbbb0f4ac1b27974e3b6055f6b3eefd0cc866161981215e1f56bcd5",
        "d1b6c78db8fe896afaefe033aeaed5ea6fa85aaa33638f0a72b9f03e35ae9dff",
    ];

    /// <summary>
    /// Makes the options invalid if their signing key has been published. Only allowed in development, where the API can
    /// usually not be reached by others.
    /// </summary>
    /// <param name="builder">The builder of the options.</param>
    /// <param name="settingName">The name of the setting for the error message, e.g. "Jwt:SigningKey".</param>
    /// <param name="getSigningKey">Returns the signing key from the options.</param>
    public static OptionsBuilder<TOptions> RejectPublishedSigningKey<TOptions>(
        this OptionsBuilder<TOptions> builder,
        string settingName,
        Func<TOptions, string?> getSigningKey)
        where TOptions : class =>
        builder.Validate<IHostEnvironment>(
            (options, environment) => environment.IsDevelopment() || !Contains(getSigningKey(options)),
            $"{settingName} has been published, so anyone could sign their own tokens with it. "
                + "Use a new random value, e.g. from: openssl rand -base64 48");

    private static bool Contains(string? signingKey) =>
        signingKey is not null && _hashes.Contains(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(signingKey.Trim()))));
}
