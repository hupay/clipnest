namespace ClipNest.Core.Models;

public sealed record ClipQuery(
    string? Text = null,
    ClipType? Type = null,
    bool FavoriteOnly = false,
    int Limit = 200,
    string? SourceApp = null,
    string? Tag = null,
    DateTimeOffset? Since = null,
    DateTimeOffset? Until = null,
    string? Project = null);
