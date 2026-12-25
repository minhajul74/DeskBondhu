using System.IO;

namespace RemoteSoft.App;

/// <summary>Where this app keeps its files for the current Windows user.</summary>
public static class AppFolder
{
    public static string File(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName, name);

    /// <summary>A path in the Windows temp folder for one session's browser data.</summary>
    public static string NewSessionFolder() =>
        Path.Combine(Path.GetTempPath(), $"{FolderName}-session-{Guid.NewGuid():N}");

    public static string[] SessionFolders() => Directory.GetDirectories(Path.GetTempPath(), $"{FolderName}-session-*");

    /// <summary>Names the lock that keeps a second copy from starting for the same Windows user.</summary>
    public static string InstanceName => $"Local\\{FolderName}-running";

    // Debug builds can run a second, separate copy on one PC to test with two accounts.
    private static string FolderName
    {
        get
        {
#if DEBUG
            var profile = Environment.GetEnvironmentVariable("REMOTESOFT_PROFILE");
            if (!string.IsNullOrEmpty(profile) && profile.All(char.IsAsciiLetterOrDigit))
            {
                return "RemoteSoft-" + profile;
            }
#endif
            return "RemoteSoft";
        }
    }
}
