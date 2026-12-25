using System.Net;
using System.Text;

namespace RemoteSoft.Core.Tests;

internal sealed record Sent(string Url, string ApiKey, string? Authorization, string Body);

/// <summary>Stands in for Supabase and records what the app sent.</summary>
internal sealed class FakeServer : HttpMessageHandler
{
    private Func<HttpResponseMessage> _respond = () => throw new HttpRequestException("offline");

    public List<Sent> Requests { get; } = [];

    public void Reply(HttpStatusCode status, string body) => _respond = () =>
        new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public void Fail() => _respond = () => throw new HttpRequestException("offline");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(new Sent(
            request.RequestUri!.ToString(),
            request.Headers.GetValues("apikey").Single(),
            request.Headers.Authorization?.ToString(),
            await request.Content!.ReadAsStringAsync(ct)));
        return _respond();
    }
}
