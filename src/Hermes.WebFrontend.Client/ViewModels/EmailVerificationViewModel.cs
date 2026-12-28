namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Sends codes to the email address of the user, and verifies the address with them. It lives as long as the app, so the wait
/// time for another code continues when the dialog or the page is closed.
/// </summary>
public sealed class EmailVerificationViewModel(
    IUserApiClient userApi,
    UserProfileRefreshStore profileRefresh,
    IToastNotificationService toastService,
    TimeProvider timeProvider)
{
    /// <summary>How long users have to wait for another code, like in the API.</summary>
    private static readonly TimeSpan _codeCooldown = TimeSpan.FromMinutes(1);

    /// <summary>For longer wait times, a message is easier to understand than a countdown.</summary>
    private static readonly TimeSpan _maxCountdown = TimeSpan.FromHours(1);

    private int _userId;
    private DateTimeOffset _nextCodeAt;
    private ITimer? _countdown;

    /// <summary>Occurs when the dialog must be rendered again, e.g. every second during the countdown.</summary>
    public event Action? StateChanged;

    /// <summary>Occurs when the address has been verified, with the new profile.</summary>
    public event Action<UserScopeDto>? Verified;

    /// <summary>Gets whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the address to which the codes are sent.</summary>
    public string Email { get; private set; } = string.Empty;

    /// <summary>Gets whether a code is being sent.</summary>
    public bool IsSending { get; private set; }

    /// <summary>Gets why no code could be sent, or <see langword="null"/>.</summary>
    public string? SendError { get; private set; }

    /// <summary>Gets or sets the code that the user has entered.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets whether the code is being checked.</summary>
    public bool IsConfirming { get; private set; }

    /// <summary>Gets what is wrong with the code, or <see langword="null"/>.</summary>
    public string? CodeError { get; private set; }

    /// <summary>Gets how many seconds the user has to wait before they can request another code.</summary>
    public int SecondsUntilNextCode => Math.Max(0, (int)Math.Ceiling((_nextCodeAt - timeProvider.GetUtcNow()).TotalSeconds));

    /// <summary>Gets the text of the button that sends another code.</summary>
    public string SendButtonText => (IsSending, SecondsUntilNextCode) switch
    {
        (true, _) => Texts.VerificationSending,
        (_, int seconds) when seconds > 0 && seconds < _maxCountdown.TotalSeconds => Texts.VerificationNewCodeIn.With(FormatCountdown(seconds)),
        _ => Texts.VerificationNewCode
    };

    /// <summary>
    /// Opens the dialog and sends a code, unless one has been sent within the last minute.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="email">The address of the user, without unsaved changes.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task OpenAsync(int userId, string email, CancellationToken cancellationToken = default)
    {
        _userId = userId;
        Email = email;
        Code = string.Empty;
        CodeError = null;
        SendError = null;
        IsOpen = true;
        StartCountdown();
        NotifyStateChanged();
        return SendCodeAsync(cancellationToken);
    }

    /// <summary>
    /// Closes the dialog. Opening it again does not shorten the wait time.
    /// </summary>
    public void Close()
    {
        StopCountdown();
        IsOpen = false;
        Code = string.Empty;
        NotifyStateChanged();
    }

    /// <summary>
    /// Sends a code. Does nothing while another one is being sent, or while the user has to wait.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task SendCodeAsync(CancellationToken cancellationToken = default)
    {
        if (IsSending || SecondsUntilNextCode > 0)
            return;

        IsSending = true;
        SendError = null;
        NotifyStateChanged();

        try
        {
            ApiResult result = await userApi.SendEmailVerificationCodeAsync(_userId, cancellationToken).ConfigureAwait(false);
            TimeSpan? waitTime = result.IsSuccess ? _codeCooldown : result.RetryAfter;
            if (waitTime is not null)
                _nextCodeAt = timeProvider.GetUtcNow() + waitTime.Value;

            // Not an error, because a code has just been sent, e.g. after registering. So the user only sees the countdown.
            bool wasJustSent = result.ProblemType == HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED && waitTime < _maxCountdown;
            SendError = wasJustSent ? null : result.ErrorMessage;
        }
        finally
        {
            IsSending = false;
            StartCountdown();
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Verifies the address with the entered code. If this is successful, the dialog closes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Whether the address is verified now.</returns>
    public async Task<bool> ConfirmAsync(CancellationToken cancellationToken = default)
    {
        CodeError = null;
        string code = string.Concat(Code.Where(character => !char.IsWhiteSpace(character)));
        if (code.Length == 0)
        {
            CodeError = Texts.VerificationCodeMissing;
            NotifyStateChanged();
            return false;
        }

        IsConfirming = true;
        NotifyStateChanged();

        try
        {
            ApiResult<UserScopeDto> result = await userApi.ConfirmEmailVerificationCodeAsync(_userId, code, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                CodeError = result.StatusCode is 400 or 404 or 422 ? Texts.VerificationCodeWrong : result.ErrorMessage;
                return false;
            }

            Close();
            toastService.ShowSuccess(Texts.VerificationDone, Texts.Email);

            if (result.Value is not null)
                Verified?.Invoke(result.Value);

            await profileRefresh.NotifyAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            IsConfirming = false;
            NotifyStateChanged();
        }
    }

    // This only updates the display. The wait time does not depend on it, because browsers pause timers of pages in the
    // background, e.g. while the user opens the mail on a phone.
    private void StartCountdown()
    {
        if (!IsOpen || SecondsUntilNextCode == 0)
            return;

        _countdown ??= timeProvider.CreateTimer(
            _ =>
            {
                if (SecondsUntilNextCode == 0)
                    StopCountdown();
                NotifyStateChanged();
            },
            null,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1));
    }

    private void StopCountdown()
    {
        _countdown?.Dispose();
        _countdown = null;
    }

    private static string FormatCountdown(int totalSeconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{totalSeconds / 60}:{totalSeconds % 60:D2}");

    private void NotifyStateChanged() => StateChanged?.Invoke();
}
