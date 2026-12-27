namespace RemoteSoft.Core.Auth;

public sealed class SessionManager(AuthClient client, ISessionStore store, TimeProvider? clock = null)
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AuthSession? Current { get; private set; }

    // Restores the saved session, checking it with the server. Returns null when there is none or
    // the server refused it. When the server is unreachable it throws and keeps the saved session.
    public Task<AuthSession?> RestoreAsync(CancellationToken ct = default) => LockedAsync(async () =>
    {
        var saved = store.Load();
        return saved is null ? null : await RefreshOrClearAsync(saved, ct);
    }, ct);

    // Returns true when signed in, or false when the email address must be confirmed first.
    public Task<bool> SignUpAsync(string email, string password, CancellationToken ct = default) => LockedAsync(async () =>
    {
        var session = await client.SignUpAsync(email, password, ct);
        if (session is null)
        {
            return false;
        }

        Keep(session);
        return true;
    }, ct);

    public Task<AuthSession> SignInAsync(string email, string password, CancellationToken ct = default) =>
        LockedAsync(async () => Keep(await client.SignInAsync(email, password, ct)), ct);

    // Returns a session that is still valid, refreshing it when needed, or null when signed out.
    public Task<AuthSession?> GetValidSessionAsync(CancellationToken ct = default) => LockedAsync(async () =>
    {
        if (Current is null || Current.ExpiresAt - RefreshMargin > _clock.GetUtcNow())
        {
            return Current;
        }

        return await RefreshOrClearAsync(Current, ct);
    }, ct);

    public Task SignOutAsync(CancellationToken ct = default) => LockedAsync(async () =>
    {
        var session = Current;
        Forget();
        if (session is not null)
        {
            try
            {
                await client.SignOutAsync(session.AccessToken, ct);
            }
            catch (ServiceException)
            {
                // The local session is already gone, which is what the user asked for.
            }
        }

        return true;
    }, ct);

    private async Task<AuthSession?> RefreshOrClearAsync(AuthSession session, CancellationToken ct)
    {
        try
        {
            return Keep(await client.RefreshAsync(session.RefreshToken, ct));
        }
        catch (ServiceException ex) when (ex.Error == ServiceError.Rejected)
        {
            Forget();
            return null;
        }
    }

    private AuthSession Keep(AuthSession session)
    {
        Current = session;
        store.Save(session);
        return session;
    }

    private void Forget()
    {
        Current = null;
        store.Clear();
    }

    // One operation at a time: a refresh token can be used only once.
    private async Task<T> LockedAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await action();
        }
        finally
        {
            _gate.Release();
        }
    }
}
