using System.Net;
using RemoteSoft.Core.Auth;
using RemoteSoft.Core.Sessions;

namespace RemoteSoft.Core.Tests;

public sealed class SessionTests : IDisposable
{
    private const string Offer = "v=0 offer a=fingerprint:sha-256 AA:BB";
    private readonly Guid _request = Guid.NewGuid();
    private readonly SessionKey _sender = new();
    private readonly SessionKey _stranger = new();
    private readonly ManualClock _clock = new();
    private readonly ControlApproval _approval;

    public SessionTests() => _approval = new ControlApproval(_clock);

    [Fact]
    public void Nothing_is_allowed_without_an_accept_on_this_pc() =>
        Assert.False(_approval.TryUse(_request, Offer, _sender.SignOffer(_request, Offer)));

    [Fact]
    public void An_accept_allows_one_connection_only()
    {
        _approval.Grant(_request, _sender.PublicKey);
        var signature = _sender.SignOffer(_request, Offer);

        Assert.True(_approval.TryUse(_request, Offer, signature));
        Assert.False(_approval.TryUse(_request, Offer, signature));
    }

    [Fact]
    public void Another_app_a_changed_offer_or_another_request_is_refused_without_using_the_approval()
    {
        _approval.Grant(_request, _sender.PublicKey);
        var signature = _sender.SignOffer(_request, Offer);
        var other = Guid.NewGuid();

        Assert.False(_approval.TryUse(_request, Offer, _stranger.SignOffer(_request, Offer)));
        Assert.False(_approval.TryUse(_request, Offer.Replace("AA", "CC"), signature));
        Assert.False(_approval.TryUse(other, Offer, _sender.SignOffer(other, Offer)));
        Assert.False(_approval.TryUse(_request, Offer, _sender.SignOffer(other, Offer)));
        Assert.False(_approval.TryUse(_request, Offer, "not base64!"));

        Assert.True(_approval.TryUse(_request, Offer, signature));
    }

    [Fact]
    public void An_accept_goes_stale()
    {
        var signature = _sender.SignOffer(_request, Offer);
        _approval.Grant(_request, _sender.PublicKey);
        _clock.Advance(ControlApproval.Lifetime - TimeSpan.FromSeconds(1));
        Assert.False(_approval.TryUse(_request, Offer, "AAAA"));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(_approval.TryUse(_request, Offer, signature));
    }

    [Fact]
    public void Revoking_or_accepting_another_request_cancels_the_approval()
    {
        var signature = _sender.SignOffer(_request, Offer);
        _approval.Grant(_request, _sender.PublicKey);
        _approval.Revoke();
        Assert.False(_approval.TryUse(_request, Offer, signature));

        _approval.Grant(_request, _sender.PublicKey);
        _approval.Grant(Guid.NewGuid(), _stranger.PublicKey);
        Assert.False(_approval.TryUse(_request, Offer, signature));
    }

    [Fact]
    public void An_answer_is_tied_to_its_offer_and_cannot_pass_as_an_offer()
    {
        var signature = _sender.SignAnswer(_request, Offer, "answer");

        Assert.True(SessionKey.VerifyAnswer(_sender.PublicKey, _request, Offer, "answer", signature));
        Assert.False(SessionKey.VerifyAnswer(_sender.PublicKey, _request, "other offer", "answer", signature));
        Assert.False(SessionKey.VerifyAnswer(_sender.PublicKey, _request, Offer, "changed", signature));
        Assert.False(SessionKey.VerifyAnswer(_stranger.PublicKey, _request, Offer, "answer", signature));
        Assert.False(SessionKey.VerifyOffer(_sender.PublicKey, _request, "answer", signature));
        Assert.False(SessionKey.VerifyOffer("garbage", _request, Offer, signature));
    }

    [Fact]
    public async Task CountTime_reports_the_time_left()
    {
        var server = new FakeServer();
        server.Reply(HttpStatusCode.OK, """[{"seconds_left":90}]""");

        Assert.Equal(TimeSpan.FromSeconds(90), await Client(server).CountTimeAsync("token", _request, ended: true));

        var sent = Assert.Single(server.Requests);
        Assert.EndsWith("/rest/v1/rpc/count_session_time", sent.Url);
        Assert.Contains("\"p_ended\":true", sent.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "[]", ServiceError.Unavailable)]
    [InlineData(HttpStatusCode.OK, "{}", ServiceError.Unavailable)]
    [InlineData(HttpStatusCode.BadRequest, "{\"code\":\"RS005\"}", ServiceError.Rejected)]
    public async Task CountTime_tells_a_closed_session_from_a_service_problem(
        HttpStatusCode status, string body, ServiceError expected)
    {
        var server = new FakeServer();
        server.Reply(status, body);

        var error = await Assert.ThrowsAsync<ServiceException>(
            () => Client(server).CountTimeAsync("token", _request, ended: false));

        Assert.Equal(expected, error.Error);
    }

    [Fact]
    public async Task Relay_servers_are_requested_for_one_session_and_passed_on()
    {
        var server = new FakeServer();
        server.Reply(HttpStatusCode.OK, """{"iceServers":[{"urls":["turn:relay.example:3478"],"username":"u","credential":"p"}]}""");

        var relay = await Client(server).GetRelayAsync("token", _request);

        Assert.Equal("""[{"urls":["turn:relay.example:3478"],"username":"u","credential":"p"}]""", relay.Servers);
        var sent = Assert.Single(server.Requests);
        Assert.EndsWith("/functions/v1/ice-servers", sent.Url);
        Assert.Equal("Bearer token", sent.Authorization);
        Assert.Contains(_request.ToString(), sent.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{}")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, """{"iceServers":[]}""")]
    [InlineData(HttpStatusCode.OK, """{"iceServers":"alert(1)"}""")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task Without_a_relay_the_session_can_still_try_directly(HttpStatusCode status, string body)
    {
        var server = new FakeServer();
        server.Reply(status, body);
        Assert.Equal(new Relay(null), await Client(server).GetRelayAsync("token", _request));
    }

    [Fact]
    public async Task A_reached_monthly_limit_is_passed_on()
    {
        var server = new FakeServer();
        server.Reply(HttpStatusCode.OK, """{"iceServers":[],"limit_reached":true}""");

        Assert.Equal(new Relay(null, LimitReached: true), await Client(server).GetRelayAsync("token", _request));
    }

    private static SessionClient Client(FakeServer server) => new(new SupabaseHttp(
        new HttpClient(server), new SupabaseOptions("https://example.supabase.co", "sb_publishable_test")));

    public void Dispose()
    {
        _sender.Dispose();
        _stranger.Dispose();
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
