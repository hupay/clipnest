namespace ClipNest.Core.Exceptions;

public sealed class ClipAlreadyExistsException : Exception
{
    public string ContentHash { get; }

    public ClipAlreadyExistsException(string contentHash, Exception? innerException = null)
        : base($"内容已存在：{contentHash}", innerException)
    {
        ContentHash = contentHash;
    }
}
