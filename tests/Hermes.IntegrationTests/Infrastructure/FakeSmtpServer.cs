using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// A small SMTP server that can cause problems on purpose. Each connection has its own behavior, which gets the current
/// step, e.g. "MAIL" or "END" (after the content of a mail). It returns another response, one of the constants, or null for
/// the normal response. Further connections use the last behavior.
/// </summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    /// <summary>Closes the connection instead of responding.</summary>
    public const string CLOSE = "close";

    /// <summary>Never responds.</summary>
    public const string NO_RESPONSE = "no response";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<string, string?>[] _behaviors;
    private readonly Task _acceptConnections;
    private int _connectionCount;

    public FakeSmtpServer(params Func<string, string?>[] behaviors)
    {
        _behaviors = behaviors.Length == 0 ? [_ => null] : behaviors;
        _listener.Start();
        _acceptConnections = AcceptConnectionsAsync();
    }

    /// <summary>The worker's settings for this server.</summary>
    public (string Name, string? Value)[] Settings =>
    [
        ("Email:Host", "127.0.0.1"),
        ("Email:Port", ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)),
    ];

    /// <summary>Holds back the response to a step until the returned task has completed.</summary>
    public Func<string, Task> BeforeResponse { get; set; } = _ => Task.CompletedTask;

    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>The commands of all connections.</summary>
    public ConcurrentQueue<string> Commands { get; } = new();

    /// <summary>The content of all mails, whether the server accepted them, and when they arrived.</summary>
    public ConcurrentQueue<(string Content, bool IsAccepted, DateTime Time)> Mails { get; } = new();

    public static string GetHeader(string mail, string name) =>
        Regex.Match(mail, $"^{name}: (.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value.Trim();

    /// <summary>
    /// Holds back the responses to a step until <paramref name="release"/> has completed.
    /// </summary>
    /// <returns>A task that completes when this number of clients are waiting for their response.</returns>
    public Task HoldBackResponses(string step, int count, Task release)
    {
        int waiting = 0;
        TaskCompletionSource areWaiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BeforeResponse = current =>
        {
            if (current != step || release.IsCompleted)
                return Task.CompletedTask;

            if (Interlocked.Increment(ref waiting) == count)
                areWaiting.SetResult();
            return release;
        };
        return areWaiting.Task;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _acceptConnections;
    }

    private async Task AcceptConnectionsAsync()
    {
        try
        {
            while (true)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                int number = Interlocked.Increment(ref _connectionCount);
                _ = HandleConnectionAsync(client, _behaviors[Math.Min(number, _behaviors.Length) - 1]);
            }
        }
        catch (OperationCanceledException)
        {
            // The server has been stopped.
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, Func<string, string?> behavior)
    {
        using TcpClient connection = client;
        try
        {
            NetworkStream stream = connection.GetStream();
            using StreamReader reader = new(stream, Encoding.Latin1);
            if (!await RespondAsync("CONNECT", behavior("CONNECT") ?? "220 Test server"))
                return;

            while (await reader.ReadLineAsync(_stop.Token) is { } line)
            {
                Commands.Enqueue(line);
                string step = line.Split(' ', ':')[0].ToUpperInvariant();
                string response = behavior(step) ?? step switch
                {
                    "EHLO" => "250-Test server\r\n250 AUTH PLAIN",
                    "AUTH" => "235 Signed in",
                    "DATA" => "354 Start",
                    "QUIT" => "221 Bye",
                    _ => "250 OK",
                };
                if (!await RespondAsync(step, response) || step == "QUIT")
                    return;

                if (step == "DATA" && response.StartsWith("354", StringComparison.Ordinal))
                {
                    StringBuilder content = new();
                    while (await reader.ReadLineAsync(_stop.Token) is { } text && text != ".")
                        content.AppendLine(text);

                    response = behavior("END") ?? "250 Accepted";
                    Mails.Enqueue((content.ToString(), response.StartsWith("250", StringComparison.Ordinal), DateTime.UtcNow));
                    if (!await RespondAsync("END", response))
                        return;
                }
            }

            async Task<bool> RespondAsync(string step, string response)
            {
                await BeforeResponse(step).WaitAsync(_stop.Token);
                if (response == CLOSE)
                    return false;

                if (response == NO_RESPONSE)
                    await Task.Delay(Timeout.Infinite, _stop.Token);

                await stream.WriteAsync(Encoding.Latin1.GetBytes(response + "\r\n"), _stop.Token);
                return true;
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            // The server has been stopped, or the client has closed the connection.
        }
    }
}
