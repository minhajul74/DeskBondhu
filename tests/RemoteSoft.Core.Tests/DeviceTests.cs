using System.Net;
using RemoteSoft.Core.Auth;

namespace RemoteSoft.Core.Tests;

public class DeviceTests
{
    private readonly FakeServer _server = new();
    private readonly DeviceClient _devices;

    public DeviceTests() => _devices = new DeviceClient(new SupabaseHttp(
        new HttpClient(_server), new SupabaseOptions("https://example.supabase.co", "sb_publishable_test")));

    [Fact]
    public async Task Register_sends_the_installation_id_as_the_signed_in_user()
    {
        var installation = Guid.NewGuid();
        _server.Reply(HttpStatusCode.OK,
            """[{"device_id":"22222222-2222-2222-2222-222222222222","device_code":"123456789"}]""");

        var device = await _devices.RegisterAsync("access", "MY-PC", installation);

        Assert.Equal("123 456 789", device.Address.ToString());
        var request = Assert.Single(_server.Requests);
        Assert.Equal("https://example.supabase.co/rest/v1/rpc/register_device", request.Url);
        Assert.Equal("Bearer access", request.Authorization);
        Assert.Contains(installation.ToString(), request.Body);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""[{"device_id":"22222222-2222-2222-2222-222222222222","device_code":"12"}]""")]
    public async Task Register_rejects_an_unexpected_reply(string body)
    {
        _server.Reply(HttpStatusCode.OK, body);

        await Assert.ThrowsAsync<ServiceException>(() => _devices.RegisterAsync("access", "MY-PC", Guid.NewGuid()));
    }

    [Fact]
    public async Task Register_explains_the_device_limit()
    {
        _server.Reply(HttpStatusCode.BadRequest, """{"code":"RS001","message":"Device limit reached"}""");

        var error = await Assert.ThrowsAsync<ServiceException>(
            () => _devices.RegisterAsync("access", "MY-PC", Guid.NewGuid()));

        Assert.Contains("maximum number of PCs", error.Message);
    }

    [Fact]
    public void InstallationId_stays_the_same_and_replaces_a_damaged_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "remotesoft-" + Guid.NewGuid());
        var path = Path.Combine(folder, "installation.id");
        try
        {
            var first = InstallationId.LoadOrCreate(path);
            Assert.Equal(first, InstallationId.LoadOrCreate(path));

            File.WriteAllText(path, "damaged");
            var second = InstallationId.LoadOrCreate(path);
            Assert.NotEqual(first, second);
            Assert.Equal(second, InstallationId.LoadOrCreate(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
