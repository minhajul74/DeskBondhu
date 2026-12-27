namespace RemoteSoft.Core.Auth;

// A signed-in user's tokens. Treat both tokens as secrets and never log them.
public sealed record AuthSession(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAt,
    Guid UserId,
    string Email)
{
    // Records print every property by default, which would leak the tokens into logs.
    public override string ToString() => $"AuthSession for user {UserId}";
}

public interface ISessionStore
{
    AuthSession? Load();
    void Save(AuthSession session);
    void Clear();
}
