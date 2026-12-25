namespace RemoteSoft.Core;

/// <summary>A random id, created once per Windows user, that lets the service recognise this PC again.</summary>
public static class InstallationId
{
    public static Guid LoadOrCreate(string path)
    {
        if (File.Exists(path) && Guid.TryParse(File.ReadAllText(path), out var saved) && saved != Guid.Empty)
        {
            return saved;
        }

        var created = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, created.ToString());
        return created;
    }
}
