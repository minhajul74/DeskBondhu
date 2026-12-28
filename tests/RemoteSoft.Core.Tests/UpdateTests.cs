using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace RemoteSoft.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Page = "https://github.com/minhajul74/RemoteSoft/releases/download/v0.3.0/RemoteSoft-Setup.exe";
    private static readonly Version Current = new(0, 2, 2);
    private static readonly byte[] Setup = Encoding.ASCII.GetBytes("the new setup");
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant();

    private readonly FakeGitHub _github = new();
    private readonly UpdateClient _updates;
    private readonly string _path = Path.GetTempFileName();

    public UpdateTests() => _updates = new UpdateClient(new HttpClient(_github));

    public void Dispose() => File.Delete(_path);

    [Fact]
    public async Task Find_returns_a_newer_release()
    {
        _github.Reply(Release());

        var update = await _updates.FindAsync(Current);

        Assert.Equal(new AppUpdate(new Version(0, 3, 0), new Uri(Page), Setup.Length, Hash), update);
        Assert.Equal("https://api.github.com/repos/minhajul74/RemoteSoft/releases/latest", _github.LastUrl);
    }

    [Theory]
    [InlineData("v0.2.2")]
    [InlineData("v0.2.1")]
    [InlineData("v0.1.10")]
    [InlineData("next")]
    public async Task Find_ignores_versions_that_are_not_newer(string tag)
    {
        _github.Reply(Release(tag: tag));

        Assert.Null(await _updates.FindAsync(Current));
    }

    [Theory]
    [InlineData("https://github.com/someone/RemoteSoft/releases/download/v0.3.0/RemoteSoft-Setup.exe")]
    [InlineData("https://github.com/minhajul74/RemoteSoft/releases/download/../../../../someone/x/RemoteSoft-Setup.exe")]
    [InlineData("https://github.com.example.com/minhajul74/RemoteSoft/releases/download/v0.3.0/RemoteSoft-Setup.exe")]
    [InlineData("http://github.com/minhajul74/RemoteSoft/releases/download/v0.3.0/RemoteSoft-Setup.exe")]
    public async Task Find_refuses_files_from_anywhere_else(string url)
    {
        _github.Reply(Release(url: url));

        Assert.Null(await _updates.FindAsync(Current));
    }

    [Fact]
    public async Task Find_needs_a_setup_file_with_a_checksum()
    {
        _github.Reply(Release(name: "RemoteSoft-win-x64.zip"));
        Assert.Null(await _updates.FindAsync(Current));

        _github.Reply(Release().Replace($"\"sha256:{Hash}\"", "null"));
        Assert.Null(await _updates.FindAsync(Current));
    }

    [Fact]
    public async Task Find_stays_quiet_when_github_cannot_answer()
    {
        _github.Reply("{}", HttpStatusCode.NotFound);
        Assert.Null(await _updates.FindAsync(Current));

        _github.Reply("not json");
        Assert.Null(await _updates.FindAsync(Current));

        _github.Fail();
        Assert.Null(await _updates.FindAsync(Current));
    }

    [Fact]
    public async Task Download_saves_the_released_file()
    {
        _github.Reply("the new setup");

        Assert.True(await _updates.DownloadAsync(Update(), _path));
        Assert.Equal(Setup, File.ReadAllBytes(_path));
        Assert.Equal(Page, _github.LastUrl);
    }

    [Theory]
    [InlineData("the bad setup")]
    [InlineData("the new")]
    [InlineData("the new setup with more")]
    public async Task Download_deletes_a_file_that_is_not_the_released_one(string content)
    {
        _github.Reply(content);

        Assert.False(await _updates.DownloadAsync(Update(), _path));
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public async Task Download_reports_a_lost_connection()
    {
        _github.Fail();

        Assert.False(await _updates.DownloadAsync(Update(), _path));
        Assert.False(File.Exists(_path));
    }

    private static AppUpdate Update() => new(new Version(0, 3, 0), new Uri(Page), Setup.Length, Hash);

    private static string Release(string tag = "v0.3.0", string name = UpdateClient.SetupName, string url = Page) =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"{{name}}","size":{{Setup.Length}},"digest":"sha256:{{Hash}}","browser_download_url":"{{url}}"}]}""";

    private sealed class FakeGitHub : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _respond = () => throw new HttpRequestException("offline");

        public string? LastUrl { get; private set; }

        public void Reply(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            _respond = () => new HttpResponseMessage(status) { Content = new StringContent(body) };

        public void Fail() => _respond = () => throw new HttpRequestException("offline");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUrl = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(_respond());
        }
    }
}
