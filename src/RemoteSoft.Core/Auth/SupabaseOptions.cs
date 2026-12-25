using System.Text;
using System.Text.Json;

namespace RemoteSoft.Core.Auth;

/// <summary>Public connection settings. Only a publishable (or legacy anon) key is accepted.</summary>
public sealed class SupabaseOptions
{
    public Uri Url { get; }
    public string PublishableKey { get; }

    public SupabaseOptions(string? url, string? publishableKey)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("The Supabase URL must be a full https:// address.");
        }

        if (string.IsNullOrWhiteSpace(publishableKey))
        {
            throw new ArgumentException("The Supabase publishable key is missing.");
        }

        var key = publishableKey.Trim();
        if (!key.StartsWith("sb_publishable_", StringComparison.Ordinal) && ReadJwtRole(key) != "anon")
        {
            throw new ArgumentException("Use the Supabase publishable key. Secret keys must never be used in the app.");
        }

        Url = new Uri(parsed.GetLeftPart(UriPartial.Authority) + "/");
        PublishableKey = key;
    }

    /// <summary>Reads {"Supabase": {"Url": "...", "PublishableKey": "..."}}.</summary>
    public static SupabaseOptions Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var section = document.RootElement.GetProperty("Supabase");
            return new SupabaseOptions(
                section.GetProperty("Url").GetString(),
                section.GetProperty("PublishableKey").GetString());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new ArgumentException("The configuration file is not valid.", ex);
        }
    }

    private static string? ReadJwtRole(string key)
    {
        var parts = key.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return document.RootElement.GetProperty("role").GetString();
        }
        catch (Exception ex) when (ex is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
