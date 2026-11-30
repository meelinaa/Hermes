namespace Hermes.WebFrontend.Session;

/// <summary>
/// Whether a visitor is signed in.
/// </summary>
internal enum SessionStatus
{
    SignedIn,

    /// <summary>
    /// The visitor has never signed in, has signed out, or the API has rejected the refresh token.
    /// </summary>
    SignedOut,

    /// <summary>
    /// The access token has expired and cannot be renewed for now, e.g. because the API is restarting. The visitor may
    /// still be signed in.
    /// </summary>
    Unavailable,
}
