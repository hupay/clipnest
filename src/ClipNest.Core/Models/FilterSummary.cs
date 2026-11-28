namespace ClipNest.Core.Models;

public sealed record FilterSummary(
    int TotalCount,
    int FavoriteCount,
    IReadOnlyDictionary<ClipType, int> TypeCounts,
    IReadOnlyList<TagCount> Tags,
    IReadOnlyList<SourceCount> Sources,
    IReadOnlyList<ProjectCount> Projects,
    int TodayCount,
    int YesterdayCount,
    int EarlierCount);

public sealed record TagCount(string Name, string? Color, int Count);

public sealed record SourceCount(string Name, int Count);

public sealed record ProjectCount(string Name, int Count);
