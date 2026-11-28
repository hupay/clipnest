using ClipNest.Core.Abstractions;

namespace ClipNest.Storage;

public sealed class FileBlobStore : IBlobStore
{
    private readonly StoragePaths _paths;

    public FileBlobStore(StoragePaths paths)
    {
        _paths = paths;
    }

    public Task<string> SaveOriginalAsync(string hash, byte[] bytes, string extension, CancellationToken cancellationToken = default) =>
        SaveAsync(hash, bytes, "blobs", extension, cancellationToken);

    public Task<string> SaveThumbnailAsync(string hash, byte[] bytes, CancellationToken cancellationToken = default) =>
        SaveAsync(hash, bytes, "thumbs", DetectImageExtension(bytes), cancellationToken);

    public async Task<byte[]?> ReadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var absolutePath = _paths.Resolve(relativePath);
        return File.Exists(absolutePath)
            ? await File.ReadAllBytesAsync(absolutePath, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public Task DeleteAsync(string? relativePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return Task.CompletedTask;

        try
        {
            var absolutePath = _paths.Resolve(relativePath);
            if (File.Exists(absolutePath)) File.Delete(absolutePath);
        }
        catch
        {
            // 删除失败不阻断数据库清理
        }

        return Task.CompletedTask;
    }

    public string GetAbsolutePath(string relativePath) => _paths.Resolve(relativePath);

    /// <summary>按文件头决定扩展名：JPEG 写 .jpg，其余（含老库的 PNG）写 .png。</summary>
    private static string DetectImageExtension(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? ".jpg" : ".png";

    private async Task<string> SaveAsync(
        string hash,
        byte[] bytes,
        string folder,
        string extension,
        CancellationToken cancellationToken)
    {
        if (hash.Length < 4) throw new ArgumentException("内容哈希长度不足", nameof(hash));

        var normalizedExtension = extension.StartsWith('.') ? extension : "." + extension;
        var relativePath = $"{folder}/{hash[..2]}/{hash.Substring(2, 2)}/{hash}{normalizedExtension}";
        var absolutePath = _paths.Resolve(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);

        var tempPath = absolutePath + ".tmp-" + Guid.NewGuid().ToString("N");
        await using (var stream = new FileStream(
            tempPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            FileOptions.Asynchronous))
        {
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, absolutePath, overwrite: true);
        return relativePath;
    }
}
