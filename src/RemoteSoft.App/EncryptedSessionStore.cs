using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using RemoteSoft.Core.Auth;

namespace RemoteSoft.App;

/// <summary>Saves the session encrypted with Windows DPAPI, readable only by the same Windows user.</summary>
public sealed class EncryptedSessionStore(string path) : ISessionStore
{
    public AuthSession? Load()
    {
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<AuthSession>(plain);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            // Missing or unreadable: the user simply signs in again.
            return null;
        }
    }

    public void Save(AuthSession session)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var plain = JsonSerializer.SerializeToUtf8Bytes(session);
            File.WriteAllBytes(path, ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // The user stays signed in for this run and signs in again next time.
        }
    }

    public void Clear()
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // Nothing was saved.
        }
    }
}
