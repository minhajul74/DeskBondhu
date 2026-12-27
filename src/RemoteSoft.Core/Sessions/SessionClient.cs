using System.Text.Json;

namespace RemoteSoft.Core.Sessions;

public sealed record SessionDetails(string Offer, string OfferSignature, string? Answer, string? AnswerSignature);

/// <summary>Passes the signed connection details between the two PCs through the database.</summary>
public sealed class SessionClient(SupabaseHttp http)
{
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

    /// <summary>Returns null until the requesting PC has sent its offer.</summary>
    /// <summary>
    /// Asks for relay servers with a short-lived password, as a JSON list for WebRTC. Returns null when no relay
    /// is available, and then only a direct connection is possible.
    /// </summary>
    public async Task<string?> GetIceServersAsync(string accessToken, Guid requestId, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var json = await http.PostAsync(
                "functions/v1/ice-servers", new { request_id = requestId }, accessToken, limit.Token);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("iceServers", out var servers)
                && servers.ValueKind == JsonValueKind.Array && servers.GetArrayLength() > 0
                    ? JsonSerializer.Serialize(servers) : null;
        }
        catch (ServiceException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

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
