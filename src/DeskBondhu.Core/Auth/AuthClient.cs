using System.Text.Json;

namespace DeskBondhu.Core.Auth;

public sealed class AuthClient(SupabaseHttp http, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<AuthSession?> SignUpAsync(string email, string password, CancellationToken ct = default)
    {
        using var json = await http.PostAsync("auth/v1/signup", new { email, password }, null, ct);
        return json.RootElement.TryGetProperty("access_token", out _) ? ReadSession(json.RootElement) : null;
    }

    public async Task<AuthSession> SignInAsync(string email, string password, CancellationToken ct = default)
    {
        using var json = await http.PostAsync(
            "auth/v1/token?grant_type=password", new { email, password }, null, ct);
        return ReadSession(json.RootElement);
    }

    public async Task<AuthSession> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        using var json = await http.PostAsync(
            "auth/v1/token?grant_type=refresh_token", new { refresh_token = refreshToken }, null, ct);
        return ReadSession(json.RootElement);
    }

    // Ends this device's session on the server. Other devices stay signed in.
    public async Task SignOutAsync(string accessToken, CancellationToken ct = default)
    {
        using var _ = await http.PostAsync("auth/v1/logout?scope=local", new { }, accessToken, ct);
    }

    private AuthSession ReadSession(JsonElement json)
    {
        try
        {
            var user = json.GetProperty("user");
            return new AuthSession(
                json.GetProperty("access_token").GetString()!,
                json.GetProperty("refresh_token").GetString()!,
                _clock.GetUtcNow().AddSeconds(json.GetProperty("expires_in").GetInt32()),
                user.GetProperty("id").GetGuid(),
                user.GetProperty("email").GetString()!);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw SupabaseHttp.UnexpectedReply(ex);
        }
    }
}
