using System.Net;
using DeskBondhu.Core.Auth;

namespace DeskBondhu.Core.Tests;

public class AuthTests
{
    private const string SessionJson = """
        {"access_token":"access-2","refresh_token":"refresh-2","expires_in":3600,
         "user":{"id":"11111111-1111-1111-1111-111111111111","email":"a@example.com"}}
        """;

    private static readonly AuthSession Saved =
        new("access-1", "refresh-1", DateTimeOffset.UnixEpoch, Guid.NewGuid(), "a@example.com");

    private readonly FakeServer _server = new();
    private readonly MemoryStore _store = new();
    private readonly SessionManager _sessions;

    public AuthTests()
    {
        var options = new SupabaseOptions("https://example.supabase.co", "sb_publishable_test");
        _sessions = new SessionManager(new AuthClient(new SupabaseHttp(new HttpClient(_server), options)), _store);
    }

    [Fact]
    public async Task SignIn_sends_the_credentials_and_saves_the_session()
    {
        _server.Reply(HttpStatusCode.OK, SessionJson);

        var session = await _sessions.SignInAsync("a@example.com", "test-password");

        var request = Assert.Single(_server.Requests);
        Assert.Equal("https://example.supabase.co/auth/v1/token?grant_type=password", request.Url);
        Assert.Equal("sb_publishable_test", request.ApiKey);
        Assert.Contains("test-password", request.Body);
        Assert.DoesNotContain("test-password", request.Url);
        Assert.Equal(session, _store.Session);
        Assert.True(session.ExpiresAt > DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"invalid_credentials\"}", ServiceError.Rejected)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", ServiceError.Unavailable)]
    [InlineData(HttpStatusCode.BadGateway, "<html>", ServiceError.Unavailable)]
    [InlineData(HttpStatusCode.OK, "<html>", ServiceError.Unavailable)]
    [InlineData(HttpStatusCode.OK, "{}", ServiceError.Unavailable)]
    public async Task SignIn_failure_leaves_the_user_signed_out(HttpStatusCode status, string body, ServiceError expected)
    {
        _server.Reply(status, body);

        var error = await Assert.ThrowsAsync<ServiceException>(() => _sessions.SignInAsync("a@example.com", "x"));

        Assert.Equal(expected, error.Error);
        Assert.Null(_sessions.Current);
        Assert.Null(_store.Session);
    }

    [Fact]
    public async Task SignUp_waits_for_confirmation_when_no_session_is_returned()
    {
        _server.Reply(HttpStatusCode.OK, """{"id":"11111111-1111-1111-1111-111111111111"}""");

        Assert.False(await _sessions.SignUpAsync("a@example.com", "test-password"));
        Assert.Null(_sessions.Current);
    }

    [Fact]
    public async Task SignUp_signs_in_at_once()
    {
        _server.Reply(HttpStatusCode.OK, SessionJson);

        Assert.True(await _sessions.SignUpAsync("a@example.com", "test-password"));
        Assert.Equal("refresh-2", _store.Session!.RefreshToken);
    }

    [Fact]
    public async Task SignUp_refuses_an_email_that_is_already_used()
    {
        _server.Reply(HttpStatusCode.UnprocessableEntity, "{\"error_code\":\"user_already_exists\"}");

        var error = await Assert.ThrowsAsync<ServiceException>(() => _sessions.SignUpAsync("a@example.com", "test-password"));

        Assert.Contains("already exists", error.Message);
        Assert.Null(_sessions.Current);
    }

    [Fact]
    public async Task Restore_refreshes_and_stores_the_new_refresh_token()
    {
        _store.Session = Saved;
        _server.Reply(HttpStatusCode.OK, SessionJson);

        await _sessions.RestoreAsync();

        Assert.Contains("refresh-1", Assert.Single(_server.Requests).Body);
        Assert.Equal("refresh-2", _store.Session!.RefreshToken);
    }

    [Fact]
    public async Task Restore_forgets_a_session_the_server_refuses()
    {
        _store.Session = Saved;
        _server.Reply(HttpStatusCode.BadRequest, "{\"error_code\":\"refresh_token_not_found\"}");

        Assert.Null(await _sessions.RestoreAsync());
        Assert.Null(_store.Session);
    }

    [Fact]
    public async Task Restore_keeps_the_saved_session_when_offline()
    {
        _store.Session = Saved;
        _server.Fail();

        var error = await Assert.ThrowsAsync<ServiceException>(() => _sessions.RestoreAsync());

        Assert.Equal(ServiceError.Unavailable, error.Error);
        Assert.Equal(Saved, _store.Session);
        Assert.Null(_sessions.Current);
    }

    [Fact]
    public async Task GetValidSession_does_not_refresh_a_fresh_session()
    {
        _server.Reply(HttpStatusCode.OK, SessionJson);
        await _sessions.SignInAsync("a@example.com", "x");

        Assert.NotNull(await _sessions.GetValidSessionAsync());
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task SignOut_clears_this_pc_even_when_offline()
    {
        _server.Reply(HttpStatusCode.OK, SessionJson);
        await _sessions.SignInAsync("a@example.com", "x");
        _server.Fail();

        await _sessions.SignOutAsync();

        Assert.Null(_sessions.Current);
        Assert.Null(_store.Session);
        Assert.EndsWith("logout?scope=local", _server.Requests[^1].Url);
    }

    [Theory]
    [InlineData("http://example.supabase.co", "sb_publishable_test")]
    [InlineData("not a url", "sb_publishable_test")]
    [InlineData("https://example.supabase.co", "")]
    [InlineData("https://example.supabase.co", "sb_secret_test")]
    [InlineData("https://example.supabase.co", "e30.eyJyb2xlIjoic2VydmljZV9yb2xlIn0.x")]
    public void Options_reject_unsafe_settings(string url, string key) =>
        Assert.Throws<ArgumentException>(() => new SupabaseOptions(url, key));

    [Fact]
    public void Session_text_does_not_contain_tokens() => Assert.DoesNotContain("refresh-1", Saved.ToString());

    private sealed class MemoryStore : ISessionStore
    {
        public AuthSession? Session { get; set; }
        public AuthSession? Load() => Session;
        public void Save(AuthSession session) => Session = session;
        public void Clear() => Session = null;
    }
}
