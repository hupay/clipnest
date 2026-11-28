namespace ClipNest.Storage;

public sealed class StoragePaths
{
    public string Root { get; }
    public string DatabasePath => Path.Combine(Root, "db", "clip.db");
    public string BlobRoot => Path.Combine(Root, "blobs");
    public string ThumbRoot => Path.Combine(Root, "thumbs");
    public string LogPath => Path.Combine(Root, "logs", "clipnest.log");

    public StoragePaths(string? root = null)
    {
        Root = string.IsNullOrWhiteSpace(root)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipNest")
            : Path.GetFullPath(root);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        Directory.CreateDirectory(BlobRoot);
        Directory.CreateDirectory(ThumbRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
    }

    public string Resolve(string relativePath) =>
        Path.GetFullPath(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    public string ToRelative(string absolutePath) =>
        Path.GetRelativePath(Root, absolutePath).Replace(Path.DirectorySeparatorChar, '/');
}
