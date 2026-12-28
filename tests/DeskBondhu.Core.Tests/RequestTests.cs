using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DeskBondhu.Core.Auth;

namespace DeskBondhu.Core.Tests;

public class RequestTests
{
    private static readonly SupabaseOptions Options = new("https://example.supabase.co", "sb_publishable_test");
    private readonly FakeServer _server = new();
    private readonly RequestClient _requests;

    public RequestTests() => _requests = new RequestClient(new SupabaseHttp(new HttpClient(_server), Options));

    [Fact]
    public async Task Send_returns_the_request_or_null_for_an_unknown_address()
    {
        DeviceAddress.TryParse("200 000 001", out var target);
        _server.Reply(HttpStatusCode.OK,
            """[{"request_id":"33333333-3333-3333-3333-333333333333","seconds_left":120}]""");
        var sent = await _requests.SendAsync("access", Guid.NewGuid(), target!, "key");
        Assert.Equal(TimeSpan.FromMinutes(2), sent!.TimeLeft);
        Assert.Contains("\"200000001\"", _server.Requests[0].Body);

        _server.Reply(HttpStatusCode.OK, "[]");
        Assert.Null(await _requests.SendAsync("access", Guid.NewGuid(), target!, "key"));
    }

    [Fact]
    public async Task ListIncoming_shows_who_is_asking()
    {
        _server.Reply(HttpStatusCode.OK, """
            [{"request_id":"33333333-3333-3333-3333-333333333333","sender_email":"a@example.com",
              "sender_device_code":"100000001","sender_device_name":"A-PC","seconds_left":90,"sender_key":"key-a"}]
            """);

        var request = Assert.Single(await _requests.ListIncomingAsync("access", Guid.NewGuid()));

        Assert.Equal("a@example.com", request.SenderEmail);
        Assert.Equal("100 000 001", request.SenderAddress.ToString());
        Assert.Equal("key-a", request.SenderKey);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"status":"surprise","receiver_key":null}]""")]
    public async Task GetState_never_guesses(string body)
    {
        _server.Reply(HttpStatusCode.OK, body);
        await Assert.ThrowsAsync<ServiceException>(() => _requests.GetStateAsync("access", Guid.NewGuid()));
    }

    [Theory]
    [InlineData("key-b", "accepted")]
    [InlineData(null, "rejected")]
    public async Task Respond_sends_the_choice_for_this_pc(string? key, string expected)
    {
        var device = Guid.NewGuid();
        _server.Reply(HttpStatusCode.NoContent, "");

        await _requests.RespondAsync("access", Guid.NewGuid(), device, key);

        var body = Assert.Single(_server.Requests).Body;
        Assert.Contains($"\"p_response\":\"{expected}\"", body);
        Assert.Contains(device.ToString(), body);
    }

    [Fact]
    public async Task Realtime_joins_reports_changes_reconnects_and_stops()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var changes = new SemaphoreSlim(0);
        var device = Guid.NewGuid();
        var token = "token-1";
        var client = new RealtimeClient(new Uri($"ws://localhost:{port}/"), _ => Task.FromResult<string?>(token))
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(100),
            FirstRetryDelay = TimeSpan.FromMilliseconds(50),
        };
        var running = client.RunAsync(device, () => changes.Release(), stop.Token);

        using (var first = (await (await listener.GetContextAsync()).AcceptWebSocketAsync(null)).WebSocket)
        {
            var join = await ReceiveAsync(first, stop.Token);
            Assert.Equal("phx_join", join.GetProperty("event").GetString());
            Assert.Equal("token-1", join.GetProperty("payload").GetProperty("access_token").GetString());
            Assert.Contains($"device_id=eq.{device}", join.ToString());

            await SendAsync(first, "system", "ok");
            await changes.WaitAsync(stop.Token);
            await SendAsync(first, "postgres_changes", "");
            await changes.WaitAsync(stop.Token);

            token = "token-2";
            JsonElement message;
            do
            {
                message = await ReceiveAsync(first, stop.Token);
            }
            while (message.GetProperty("event").GetString() == "heartbeat");
            Assert.Equal("access_token", message.GetProperty("event").GetString());
            first.Abort();
        }

        using var second = (await (await listener.GetContextAsync()).AcceptWebSocketAsync(null)).WebSocket;
        var again = await ReceiveAsync(second, stop.Token);
        Assert.Equal("token-2", again.GetProperty("payload").GetProperty("access_token").GetString());

        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Realtime_address_is_encrypted() => Assert.Equal(
        "wss://example.supabase.co/realtime/v1/websocket?vsn=1.0.0&apikey=sb_publishable_test",
        RealtimeClient.SocketUri(Options).AbsoluteUri.Replace(":443", ""));

    private static Task SendAsync(WebSocket socket, string name, string status) => socket.SendAsync(
        Encoding.UTF8.GetBytes(
            $$"""{"topic":"realtime:connection-requests","event":"{{name}}","payload":{"status":"{{status}}"},"ref":null}"""),
        WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[16384];
        var result = await socket.ReceiveAsync(buffer, ct);
        return JsonDocument.Parse(buffer.AsMemory(0, result.Count)).RootElement;
    }
}
