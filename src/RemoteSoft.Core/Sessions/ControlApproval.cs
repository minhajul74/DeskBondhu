namespace RemoteSoft.Core.Sessions;

/// <summary>
/// The receiving PC's own record that the person here pressed Accept. Screen sharing may start only
/// through <see cref="TryUse"/>. It lives in memory only: an "accepted" status in the database, or an
/// Accept pressed before the app restarted, allows nothing.
/// </summary>
public sealed class ControlApproval(TimeProvider? clock = null)
{
    /// <summary>How long the other PC has to connect after Accept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private (Guid RequestId, string SenderKey, long AcceptedAt)? _approval;

    /// <summary>Call only when the person presses Accept. Replaces any earlier unused approval.</summary>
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

    /// <summary>
    /// Checks a connection offer and uses up the approval. True only once, within the lifetime, for the
    /// approved request, and only when signed with the key shown in that request.
    /// A wrong offer does not use it up, so a stranger cannot block the real one.
    /// </summary>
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
