using System.Text.Json;

namespace RemoteSoft.Core.Sessions;

public sealed record SessionDetails(string Offer, string OfferSignature, string? Answer, string? AnswerSignature);

// Servers is null when no relay is available.
public sealed record Relay(string? Servers, bool LimitReached = false);

public sealed class SessionClient(SupabaseHttp http)
{
    // The database keeps the real limit. The app uses this one until the first answer arrives.
    public static readonly TimeSpan DailyLimit = TimeSpan.FromHours(2);

    public const string DailyLimitMessage =
        "Your 2 hours for today are used up. You can connect again after midnight (Bangladesh time).";

    // Counts the time since the last call and returns how much is left today.
    public async Task<TimeSpan> CountTimeAsync(
        string accessToken, Guid requestId, bool ended, CancellationToken ct = default)
    {
        using var json = await http.PostAsync("rest/v1/rpc/count_session_time",
            new { p_request_id = requestId, p_ended = ended }, accessToken, ct);
        try
        {
            return TimeSpan.FromSeconds(json.RootElement[0].GetProperty("seconds_left").GetInt32());
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException
            or FormatException or IndexOutOfRangeException)
        {
            throw SupabaseHttp.UnexpectedReply(ex);
        }
    }

    public async Task SendOfferAsync(
        string accessToken, Guid requestId, string offer, string signature, CancellationToken ct = default)
    {
        using var _ = await http.PostAsync("rest/v1/rpc/send_session_offer",
            new { p_request_id = requestId, p_offer = offer, p_signature = signature }, accessToken, ct);
    }

    public async Task SendAnswerAsync(
        string accessToken, Guid requestId, Guid ownDeviceId, string answer, string signature, CancellationToken ct = default)
    {
        using var _ = await http.PostAsync("rest/v1/rpc/send_session_answer", new
        {
            p_request_id = requestId,
            p_device_id = ownDeviceId,
            p_answer = answer,
            p_signature = signature,
        }, accessToken, ct);
    }

    public async Task<Relay> GetRelayAsync(string accessToken, Guid requestId, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var json = await http.PostAsync(
                "functions/v1/ice-servers", new { request_id = requestId }, accessToken, limit.Token);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new Relay(null);
            }

            var limitReached = json.RootElement.TryGetProperty("limit_reached", out var limited)
                && limited.ValueKind == JsonValueKind.True;
            var usable = json.RootElement.TryGetProperty("iceServers", out var servers)
                && servers.ValueKind == JsonValueKind.Array && servers.GetArrayLength() > 0;
            return new Relay(usable ? JsonSerializer.Serialize(servers) : null, limitReached);
        }
        catch (ServiceException)
        {
            return new Relay(null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new Relay(null);
        }
    }

    // Returns null until the requesting PC has sent its offer.
    public async Task<SessionDetails?> GetAsync(string accessToken, Guid requestId, CancellationToken ct = default)
    {
        using var json = await http.PostAsync(
            "rest/v1/rpc/get_session_details", new { p_request_id = requestId }, accessToken, ct);
        try
        {
            return json.RootElement.EnumerateArray().Select(row => new SessionDetails(
                row.GetProperty("offer").GetString() ?? throw new FormatException("Missing offer."),
                row.GetProperty("offer_signature").GetString() ?? throw new FormatException("Missing signature."),
                row.GetProperty("answer").GetString(),
                row.GetProperty("answer_signature").GetString())).SingleOrDefault();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw SupabaseHttp.UnexpectedReply(ex);
        }
    }
}
