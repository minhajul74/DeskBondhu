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
