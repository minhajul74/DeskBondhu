using System.Security.Cryptography;
using System.Text.Json;

namespace RemoteSoft.Core;

public sealed record AppUpdate(Version Version, Uri Setup, long Size, string Sha256);

// Finds and downloads newer versions from the GitHub releases of this project. Nothing else is accepted.
public sealed class UpdateClient(HttpClient http)
{
    public const string SetupName = "RemoteSoft-Setup.exe";
    private const string LatestRelease = "https://api.github.com/repos/minhajul74/RemoteSoft/releases/latest";
    private const string Downloads = "https://github.com/minhajul74/RemoteSoft/releases/download/";
    private const long MaxSize = 500_000_000;

    // Returns null when there is no newer version or GitHub cannot be reached.
    public async Task<AppUpdate?> FindAsync(Version current, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
            request.Headers.Add("User-Agent", "RemoteSoft");
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return Read(json.RootElement) is { } update && update.Version > current ? update : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    // Saves the setup file. Returns false and leaves no file when the download fails or is not the released file.
    public async Task<bool> DownloadAsync(AppUpdate update, string path, IProgress<int>? percent = null, CancellationToken ct = default)
    {
        var valid = false;
        try
        {
            using var response = await http.GetAsync(update.Setup, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            valid = await SaveAsync(source, update, path, percent, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
        }

        if (!valid)
        {
            File.Delete(path);
        }

        return valid;
    }

    private static async Task<bool> SaveAsync(
        Stream source, AppUpdate update, string path, IProgress<int>? percent, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > update.Size)
            {
                return false;
            }

            hash.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            percent?.Report((int)(total * 100 / update.Size));
        }

        return Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static AppUpdate? Read(JsonElement release)
    {
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version))
        {
            return null;
        }

        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != SetupName)
            {
                continue;
            }

            var setup = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.GetProperty("digest").GetString();
            return setup.AbsoluteUri.StartsWith(Downloads, StringComparison.Ordinal) && size is > 0 and <= MaxSize
                && digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.Ordinal)
                    ? new AppUpdate(version, setup, size, digest[7..])
                    : null;
        }

        return null;
    }
}
