namespace DeskBondhu.Core.Auth;

public sealed record AuthSession(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAt,
    Guid UserId,
    string Email)
{
    // The default ToString of a record would print the tokens.
    public override string ToString() => $"AuthSession for user {UserId}";
}

public interface ISessionStore
{
    AuthSession? Load();
    void Save(AuthSession session);
    void Clear();
}
