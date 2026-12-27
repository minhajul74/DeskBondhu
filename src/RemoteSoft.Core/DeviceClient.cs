using System.Text.Json;

namespace RemoteSoft.Core;

public sealed record RegisteredDevice(Guid Id, DeviceAddress Address);

public sealed class DeviceClient(SupabaseHttp http)
{
    // Registers this PC, or returns its existing address when it is already known.
    public async Task<RegisteredDevice> RegisterAsync(
        string accessToken, string deviceName, Guid installationId, CancellationToken ct = default)
    {
        using var json = await http.PostAsync(
            "rest/v1/rpc/register_device",
            new { p_device_name = deviceName, p_installation_id = installationId },
            accessToken, ct);
        try
        {
            var row = json.RootElement.EnumerateArray().Single();
            if (DeviceAddress.TryParse(row.GetProperty("device_code").GetString(), out var address))
            {
                return new RegisteredDevice(row.GetProperty("device_id").GetGuid(), address);
            }
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw SupabaseHttp.UnexpectedReply(ex);
        }

        throw SupabaseHttp.UnexpectedReply();
    }
}
