using System.IO;

namespace RemoteSoft.App;

public static class AppFolder
{
    public static string File(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName, name);

    public static string NewTemporaryFolder() =>
        Path.Combine(Path.GetTempPath(), $"{FolderName}-session-{Guid.NewGuid():N}");

    public static string[] TemporaryFolders() => Directory.GetDirectories(Path.GetTempPath(), $"{FolderName}-session-*");

    public static string InstanceName => $"Local\\{FolderName}-running";

    // Debug builds can use a separate profile, to test two accounts on one PC.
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
