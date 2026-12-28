namespace RemoteSoft.Core.Sessions;

// Remembers that the person at this PC pressed Accept. Sharing starts only when TryUse returns true, so an
// "accepted" status in the database is not enough. Kept in memory only.
public sealed class ControlApproval(TimeProvider? clock = null)
{
    // How long the other PC has to connect after Accept.
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private (Guid RequestId, string SenderKey, long AcceptedAt)? _approval;

    // Call only when the person presses Accept. Replaces an earlier approval.
    public void Grant(Guid requestId, string senderKey)
    {
        lock (_gate)
        {
            _approval = (requestId, senderKey, _clock.GetTimestamp());
        }
    }

    public void Revoke()
    {
        lock (_gate)
        {
            _approval = null;
        }
    }

    // Works once, and only for an offer signed with the key from the accepted request.
    // A wrong offer does not use up the approval, so a stranger cannot block the real one.
    public bool TryUse(Guid requestId, string offer, string signature)
    {
        lock (_gate)
        {
            if (_approval is not { } approval || approval.RequestId != requestId)
            {
                return false;
            }

            if (_clock.GetElapsedTime(approval.AcceptedAt) >= Lifetime)
            {
                _approval = null;
                return false;
            }

            if (!SessionKey.VerifyOffer(approval.SenderKey, requestId, offer, signature))
            {
                return false;
            }

            _approval = null;
            return true;
        }
    }
}
