namespace ClipNest.Core.Abstractions;

public interface IBlobStore
{
    Task<string> SaveOriginalAsync(string hash, byte[] bytes, string extension, CancellationToken cancellationToken = default);

    Task<string> SaveThumbnailAsync(string hash, byte[] bytes, CancellationToken cancellationToken = default);

    Task<byte[]?> ReadAsync(string relativePath, CancellationToken cancellationToken = default);

    Task DeleteAsync(string? relativePath, CancellationToken cancellationToken = default);

    string GetAbsolutePath(string relativePath);
}
