using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RemoteSoft.Core.Auth;

namespace RemoteSoft.Core;

public enum ServiceError
{
    /// <summary>The server refused the request, for example because of a wrong password.</summary>
    Rejected,

    /// <summary>The server could not be reached or is temporarily failing.</summary>
    Unavailable,
}

/// <summary>A failed request whose message is safe to show to the user.</summary>
public sealed class ServiceException(ServiceError error, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ServiceError Error { get; } = error;
}

/// <summary>Sends JSON requests to Supabase and turns failures into readable errors.</summary>
public sealed class SupabaseHttp(HttpClient http, SupabaseOptions options)
{
    public async Task<JsonDocument> PostAsync(string path, object body, string? accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.Url, path))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("apikey", options.PublishableKey);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        try
        {
            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                throw ToException(response.StatusCode, text);
            }

            return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ServiceException(ServiceError.Unavailable,
                "Could not reach the RemoteSoft service. Check your internet connection and try again.", ex);
        }
    }

    public static ServiceException UnexpectedReply(Exception? inner = null) =>
        new(ServiceError.Unavailable, "The service sent an unexpected reply. Try again.", inner);

    private static ServiceException ToException(HttpStatusCode status, string body)
    {
        if (status == HttpStatusCode.TooManyRequests)
        {
            return new ServiceException(ServiceError.Unavailable, "Too many attempts. Wait a few minutes and try again.");
        }

        if ((int)status >= 500)
        {
            return new ServiceException(ServiceError.Unavailable, "The service is temporarily unavailable. Try again later.");
        }

        return new ServiceException(ServiceError.Rejected, ReadErrorCode(body) switch
        {
            "invalid_credentials" => "The email or password is incorrect.",
            "email_not_confirmed" => "Confirm your email address first, then sign in.",
            "user_already_exists" or "email_exists" => "An account with this email already exists. Sign in instead.",
            "weak_password" => "This password is too weak. Use a longer one with mixed characters.",
            "email_address_invalid" or "validation_failed" => "Enter a valid email address and password.",
            "signup_disabled" or "email_provider_disabled" => "Registration is currently turned off.",
            "refresh_token_not_found" or "refresh_token_already_used" or "session_expired" or "session_not_found"
                => "Your session has ended. Sign in again.",
            "RS001" => "This account already has the maximum number of PCs.",
            "RS002" => "Too many requests. Wait five minutes and try again.",
            "RS003" => "That address belongs to your own account. Ask someone with a different account.",
            "RS004" => "This request is no longer open.",
            "RS005" => "This session is no longer open. Send a new request.",
            "PGRST202" => "The RemoteSoft service has not been updated for this version of the app.",
            _ => $"The request was refused (HTTP {(int)status}).",
        });
    }

    // Supabase Auth names the field "error_code"; database functions name it "code".
    private static string? ReadErrorCode(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return (json.RootElement.TryGetProperty("error_code", out var code)
                    || json.RootElement.TryGetProperty("code", out code))
                && code.ValueKind == JsonValueKind.String ? code.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
