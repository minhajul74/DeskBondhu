using System.Net.WebSockets;
using System.Text.Json;
using RemoteSoft.Core.Auth;

namespace RemoteSoft.Core;

/// <summary>
/// Listens for changes to this PC's connection requests over Supabase Realtime.
/// A notification only means "look again": the app always reads the actual request from the database.
/// </summary>
public sealed class RealtimeClient(Uri socketUri, Func<CancellationToken, Task<string?>> getAccessToken)
{
    private const string Topic = "realtime:connection-requests";
    private const int MaxMessageBytes = 256 * 1024;

    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(25);
    public TimeSpan FirstRetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public static Uri SocketUri(SupabaseOptions options) => new UriBuilder(options.Url)
    {
        Scheme = "wss",
        Path = "realtime/v1/websocket",
        Query = "vsn=1.0.0&apikey=" + Uri.EscapeDataString(options.PublishableKey),
    }.Uri;

    /// <summary>Stays connected until cancelled, reconnecting with growing delays.</summary>
    public async Task RunAsync(Guid deviceId, Action changed, CancellationToken ct)
    {
        var delay = FirstRetryDelay;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(deviceId, () => { delay = FirstRetryDelay; changed(); }, ct);
            }
            catch (Exception ex) when (ex is WebSocketException or JsonException or ServiceException
                or OperationCanceledException or IOException)
            {
                // Try again below. The app also checks for requests on a timer meanwhile.
            }

            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    private async Task ListenAsync(Guid deviceId, Action changed, CancellationToken ct)
    {
        if (await getAccessToken(ct) is not { } token)
        {
            return;
        }

        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(socketUri, ct);
        await SendAsync(socket, Topic, "phx_join", new
        {
            config = new { postgres_changes = new[] { Watch("device_id", deviceId), Watch("sender_device_id", deviceId) } },
            access_token = token,
        }, ct);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = HeartbeatAsync(socket, token, stop.Token);
        var reading = ReadAsync(socket, changed, stop.Token);
        try
        {
            await await Task.WhenAny(heartbeat, reading);
        }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(heartbeat, reading).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    private static object Watch(string column, Guid deviceId) =>
        new { @event = "*", schema = "public", table = "connection_requests", filter = $"{column}=eq.{deviceId}" };

    private async Task HeartbeatAsync(ClientWebSocket socket, string token, CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(HeartbeatInterval, ct);
            await SendAsync(socket, "phoenix", "heartbeat", new { }, ct);

            // Access tokens expire, so pass on the new one after each refresh.
            var current = await getAccessToken(ct);
            if (current is null)
            {
                return;
            }

            if (current != token)
            {
                token = current;
                await SendAsync(socket, Topic, "access_token", new { access_token = token }, ct);
            }
        }
    }

    private static async Task ReadAsync(ClientWebSocket socket, Action changed, CancellationToken ct)
    {
        var buffer = new byte[8192];
        while (true)
        {
            using var message = new MemoryStream();
            ValueWebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                if (part.MessageType == WebSocketMessageType.Close || message.Length + part.Count > MaxMessageBytes)
                {
                    return;
                }

                message.Write(buffer, 0, part.Count);
            }
            while (!part.EndOfMessage);

            using var json = JsonDocument.Parse(message.ToArray());
            var root = json.RootElement;
            if (!root.TryGetProperty("topic", out var topic) || topic.GetString() != Topic
                || !root.TryGetProperty("event", out var name))
            {
                continue;
            }

            switch (name.GetString())
            {
                // "system" confirms the subscription, so look for anything missed while disconnected.
                case "postgres_changes":
                case "system" when IsOk(root):
                    changed();
                    break;
                case "system":
                case "phx_reply" when !IsOk(root):
                case "phx_error":
                case "phx_close":
                    return;
            }
        }
    }

    private static bool IsOk(JsonElement message) =>
        message.TryGetProperty("payload", out var payload)
        && payload.TryGetProperty("status", out var status)
        && status.GetString() == "ok";

    private static Task SendAsync(ClientWebSocket socket, string topic, string name, object payload, CancellationToken ct) =>
        socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(new { topic, @event = name, payload, @ref = "1" }),
            WebSocketMessageType.Text, endOfMessage: true, ct);
}
