namespace ClipNest.Core.Services;

public static class UrlClassifier
{
    public static bool TryGetHttpUri(string? text, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var candidate = text.Trim();
        if (candidate.Length is < 8 or > 2048) return false;
        if (candidate.Any(char.IsWhiteSpace)) return false;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return false;

        uri = parsed;
        return true;
    }
}
