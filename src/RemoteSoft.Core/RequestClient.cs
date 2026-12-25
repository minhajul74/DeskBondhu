using System.Text.Json;

namespace RemoteSoft.Core;

public enum RequestStatus { Pending, Accepted, Rejected, Cancelled, Expired }

/// <summary>A request this PC sent.</summary>
public sealed record SentRequest(Guid Id, TimeSpan TimeLeft);

/// <summary>The other PC's key is known once it accepts.</summary>
public sealed record SentRequestState(RequestStatus Status, string? ReceiverKey);

/// <summary>A request another user sent to this PC.</summary>
public sealed record IncomingRequest(
    Guid Id, string SenderEmail, DeviceAddress SenderAddress, string SenderDeviceName, TimeSpan TimeLeft,
    string SenderKey);

/// <summary>Calls the connection request functions in the database.</summary>
public sealed class RequestClient(SupabaseHttp http)
{
    /// <summary>Asks another PC for control. Returns null when no PC has this address.</summary>
    public async Task<SentRequest?> SendAsync(
        string accessToken, Guid ownDeviceId, DeviceAddress target, string ownKey, CancellationToken ct = default)
    {
        var rows = await CallAsync("send_connection_request",
            new { p_sender_device_id = ownDeviceId, p_device_code = target.Value, p_sender_key = ownKey }, accessToken,
            row => new SentRequest(row.GetProperty("request_id").GetGuid(), ReadTimeLeft(row)), ct);
        return rows.SingleOrDefault();
    }

    public async Task<SentRequestState> GetStateAsync(string accessToken, Guid requestId, CancellationToken ct = default)
    {
        var rows = await CallAsync("get_sent_request", new { p_request_id = requestId }, accessToken,
            row => new SentRequestState(row.GetProperty("status").GetString() switch
            {
                "pending" => RequestStatus.Pending,
                "accepted" => RequestStatus.Accepted,
                "rejected" => RequestStatus.Rejected,
                "cancelled" => RequestStatus.Cancelled,
                "expired" => RequestStatus.Expired,
                _ => throw new FormatException("Unknown request status."),
            }, row.GetProperty("receiver_key").GetString()), ct);
        return rows.Count == 1 ? rows[0] : throw SupabaseHttp.UnexpectedReply();
    }

    public Task<IReadOnlyList<IncomingRequest>> ListIncomingAsync(
        string accessToken, Guid ownDeviceId, CancellationToken ct = default) =>
        CallAsync("list_incoming_requests", new { p_device_id = ownDeviceId }, accessToken, row =>
        {
            if (!DeviceAddress.TryParse(row.GetProperty("sender_device_code").GetString(), out var address))
            {
                throw new FormatException("Invalid device address.");
            }

            return new IncomingRequest(
                row.GetProperty("request_id").GetGuid(),
                row.GetProperty("sender_email").GetString() ?? throw new FormatException("Missing email."),
                address,
                row.GetProperty("sender_device_name").GetString() ?? "",
                ReadTimeLeft(row),
                row.GetProperty("sender_key").GetString() ?? throw new FormatException("Missing key."));
        }, ct);

    /// <param name="ownKey">This PC's key for the session to accept, or null to reject.</param>
    public async Task RespondAsync(
        string accessToken, Guid requestId, Guid ownDeviceId, string? ownKey, CancellationToken ct = default)
    {
        using var _ = await http.PostAsync("rest/v1/rpc/respond_to_request", new
        {
            p_request_id = requestId,
            p_device_id = ownDeviceId,
            p_response = ownKey is null ? "rejected" : "accepted",
            p_receiver_key = ownKey,
        }, accessToken, ct);
    }

    public async Task CancelAsync(string accessToken, Guid requestId, CancellationToken ct = default)
    {
        using var _ = await http.PostAsync(
            "rest/v1/rpc/cancel_request", new { p_request_id = requestId }, accessToken, ct);
    }

    private static TimeSpan ReadTimeLeft(JsonElement row) =>
        TimeSpan.FromSeconds(row.GetProperty("seconds_left").GetInt32());

    private async Task<IReadOnlyList<T>> CallAsync<T>(
        string function, object body, string accessToken, Func<JsonElement, T> read, CancellationToken ct)
    {
        using var json = await http.PostAsync("rest/v1/rpc/" + function, body, accessToken, ct);
        try
        {
            return json.RootElement.EnumerateArray().Select(read).ToList();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw SupabaseHttp.UnexpectedReply(ex);
        }
    }
}
