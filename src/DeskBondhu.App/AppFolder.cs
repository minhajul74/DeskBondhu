using System.IO;

namespace DeskBondhu.App;

public static class AppFolder
{
    public static string File(string name) => Path.Combine(DataFolder(FolderName), name);

    // Until version 0.3.0 the app was called RemoteSoft. This keeps the sign-in and the address from that time.
    public static void MoveOldFiles()
    {
        var old = DataFolder(OldFolderName);
        if (!Directory.Exists(old))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(DataFolder(FolderName));
            foreach (var file in Directory.GetFiles(old))
            {
                var target = File(Path.GetFileName(file));
                if (!System.IO.File.Exists(target))
                {
                    System.IO.File.Move(file, target);
                }
            }

            Directory.Delete(old, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    }

    public static string NewTemporaryFolder() =>
        Path.Combine(Path.GetTempPath(), $"{FolderName}-session-{Guid.NewGuid():N}");

    public static string[] TemporaryFolders() => Directory.GetDirectories(Path.GetTempPath(), $"{FolderName}-session-*");

    public static string InstanceName => $"Local\\{FolderName}-running";

    public static string OldInstanceName => $"Local\\{OldFolderName}-running";

    private static string OldFolderName => FolderName.Replace("DeskBondhu", "RemoteSoft");

    private static string DataFolder(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);

    // Debug builds can use a separate profile, to test two accounts on one PC.
    private static string FolderName
    {
        get
        {
#if DEBUG
            var profile = Environment.GetEnvironmentVariable("DESKBONDHU_PROFILE");
            if (!string.IsNullOrEmpty(profile) && profile.All(char.IsAsciiLetterOrDigit))
            {
                return "DeskBondhu-" + profile;
            }
#endif
            return "DeskBondhu";
        }
    }
}
