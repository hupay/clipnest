using System.Globalization;
using System.Text;
using ClipNest.Core.Abstractions;
using ClipNest.Core.Exceptions;
using ClipNest.Core.Models;
using ClipNest.Core.Services;
using Microsoft.Data.Sqlite;

namespace ClipNest.Storage;

public sealed class SqliteClipRepository : IClipRepository
{
    private const string ItemColumns = """
        c.id, c.type, c.content_hash, c.title, c.blob_id, c.text_content,
        c.source_app, c.source_title, c.created_at, c.last_seen_at, c.hit_count,
        c.favorite, c.meta_json, c.size_label, b.path, b.thumb_path,
        (SELECT GROUP_CONCAT(t.name, char(31)) FROM clip_tag ct JOIN tag t ON t.id = ct.tag_id WHERE ct.clip_id = c.id) AS tags,
        c.project
        """;

    private readonly StoragePaths _paths;
    private readonly string _connectionString;
    private string? _ftsTokenizer;

    public SqliteClipRepository(StoragePaths paths)
    {
        _paths = paths;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _paths.EnsureCreated();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        _ = await ScalarAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA synchronous=NORMAL;", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA busy_timeout=3000;", cancellationToken).ConfigureAwait(false);

        var versionValue = await ScalarAsync(connection, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false);
        var version = Convert.ToInt32(versionValue, CultureInfo.InvariantCulture);

        // 表创建是幂等的：老库也通过这里补齐新增表（例如标签）
        await ExecuteAsync(connection, SqliteSchema.CreateTables, cancellationToken).ConfigureAwait(false);
        await EnsureProjectColumnAsync(connection, cancellationToken).ConfigureAwait(false);

        var tokenizer = await EnsureFtsAsync(connection, cancellationToken).ConfigureAwait(false);
        if (string.Equals(tokenizer, "trigram", StringComparison.OrdinalIgnoreCase))
            _ftsTokenizer = "trigram";

        if (version < SqliteSchema.Version)
        {
            await ExecuteAsync(
                connection,
                $"PRAGMA user_version={SqliteSchema.Version};",
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<ClipItem?> GetByHashAsync(string contentHash, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ItemColumns} FROM clip_item c LEFT JOIN blob b ON b.id = c.blob_id WHERE c.content_hash = $hash LIMIT 1;";
        command.Parameters.AddWithValue("$hash", contentHash);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<ClipItem?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ItemColumns} FROM clip_item c LEFT JOIN blob b ON b.id = c.blob_id WHERE c.id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<ClipItem> InsertAsync(ClipItem item, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO clip_item
                (type, content_hash, title, blob_id, text_content, source_app, source_title,
                 created_at, last_seen_at, hit_count, favorite, meta_json, size_label, project)
            VALUES
                ($type, $hash, $title, $blobId, $text, $sourceApp, $sourceTitle,
                 $created, $seen, $hits, $favorite, $meta, $sizeLabel, $project)
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$type", item.Type.ToStorageValue());
        command.Parameters.AddWithValue("$hash", item.ContentHash);
        command.Parameters.AddWithValue("$title", item.Title);
        AddNullable(command, "$blobId", item.BlobId);
        AddNullable(command, "$text", item.TextContent);
        AddNullable(command, "$sourceApp", item.SourceApp);
        AddNullable(command, "$sourceTitle", item.SourceTitle);
        command.Parameters.AddWithValue("$created", item.CreatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$seen", item.LastSeenAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$hits", item.HitCount);
        command.Parameters.AddWithValue("$favorite", item.Favorite ? 1 : 0);
        AddNullable(command, "$meta", item.MetaJson);
        AddNullable(command, "$sizeLabel", item.SizeLabel);
        AddNullable(command, "$project", ProjectName.Normalize(item.Project));

        try
        {
            var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            var id = Convert.ToInt64(result, CultureInfo.InvariantCulture);
            return item with { Id = id };
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            throw new ClipAlreadyExistsException(item.ContentHash, exception);
        }
    }

    public async Task<bool> TouchAsync(long id, DateTimeOffset seenAt, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE clip_item SET last_seen_at = $seen, hit_count = hit_count + 1 WHERE id = $id;";
        command.Parameters.AddWithValue("$seen", seenAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task<bool> SetFavoriteAsync(long id, bool favorite, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE clip_item SET favorite = $favorite WHERE id = $id;";
        command.Parameters.AddWithValue("$favorite", favorite ? 1 : 0);
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task SetProjectAsync(long id, string? project, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE clip_item SET project = $project WHERE id = $id;";
        AddNullable(command, "$project", ProjectName.Normalize(project));
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM clip_item WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task DeleteBlobAsync(string blobId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM blob WHERE id = $id;";
        command.Parameters.AddWithValue("$id", blobId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ClipItem>> SearchAsync(ClipQuery query, CancellationToken cancellationToken = default)
    {
        var text = query.Text?.Trim();
        var useFts = _ftsTokenizer == "trigram" && text is { Length: >= 3 };

        try
        {
            return await SearchCoreAsync(query, text, useFts, cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException) when (useFts)
        {
            // FTS 语法异常时回退 LIKE，保证搜索不中断
            return await SearchCoreAsync(query, text, useFts: false, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<ClipItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ItemColumns} FROM clip_item c LEFT JOIN blob b ON b.id = c.blob_id ORDER BY c.created_at;";

        var items = new List<ClipItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            items.Add(Map(reader));

        return items;
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var value = await ScalarAsync(connection, "SELECT COUNT(*) FROM clip_item;", cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    public async Task<StorageStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var count = Convert.ToInt32(
            await ScalarAsync(connection, "SELECT COUNT(*) FROM clip_item;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);
        var hits = Convert.ToInt32(
            await ScalarAsync(connection, "SELECT COALESCE(SUM(hit_count), 0) FROM clip_item;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);

        return new StorageStats(count, GetDatabaseBytes(), hits);
    }

    public async Task UpsertBlobAsync(BlobRecord blob, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO blob (id, mime, path, bytes, width, height, thumb_path)
            VALUES ($id, $mime, $path, $bytes, $width, $height, $thumb)
            ON CONFLICT(id) DO NOTHING;
            """;

        command.Parameters.AddWithValue("$id", blob.Id);
        command.Parameters.AddWithValue("$mime", blob.Mime);
        command.Parameters.AddWithValue("$path", blob.RelativePath);
        command.Parameters.AddWithValue("$bytes", blob.Bytes);
        AddNullable(command, "$width", blob.Width);
        AddNullable(command, "$height", blob.Height);
        AddNullable(command, "$thumb", blob.ThumbRelativePath);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateOcrTextAsync(long id, string text, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE clip_item SET text_content = $text WHERE id = $id;";
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsImageAsync(
        long id,
        string contentHash,
        string blobId,
        string title,
        string metaJson,
        string sizeLabel,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE clip_item
            SET type = 'image',
                content_hash = $hash,
                blob_id = $blobId,
                title = $title,
                text_content = NULL,
                meta_json = $meta,
                size_label = $size
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$hash", contentHash);
        command.Parameters.AddWithValue("$blobId", blobId);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$meta", metaJson);
        command.Parameters.AddWithValue("$size", sizeLabel);
        command.Parameters.AddWithValue("$id", id);

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            throw new ClipAlreadyExistsException(contentHash, exception);
        }
    }

    public async Task UpdateAsVideoAsync(
        long id,
        string contentHash,
        string blobId,
        string title,
        string text,
        string metaJson,
        string sizeLabel,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE clip_item
            SET type = 'video',
                content_hash = $hash,
                blob_id = $blobId,
                title = $title,
                text_content = $text,
                meta_json = $meta,
                size_label = $size
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$hash", contentHash);
        command.Parameters.AddWithValue("$blobId", blobId);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$meta", metaJson);
        command.Parameters.AddWithValue("$size", sizeLabel);
        command.Parameters.AddWithValue("$id", id);

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            throw new ClipAlreadyExistsException(contentHash, exception);
        }
    }

    public async Task AddTagAsync(long clipId, string tagName, CancellationToken cancellationToken = default)
    {
        var normalized = TagName.Normalize(tagName);
        if (normalized is null) return;

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO tag (name, color) VALUES ($name, $color);
            INSERT OR IGNORE INTO clip_tag (clip_id, tag_id)
            SELECT $clipId, id FROM tag WHERE name = $name;
            """;
        command.Parameters.AddWithValue("$name", normalized);
        command.Parameters.AddWithValue("$color", TagPalette.ColorFor(normalized));
        command.Parameters.AddWithValue("$clipId", clipId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveTagAsync(long clipId, string tagName, CancellationToken cancellationToken = default)
    {
        var normalized = TagName.Normalize(tagName);
        if (normalized is null) return;

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM clip_tag
            WHERE clip_id = $clipId
              AND tag_id = (SELECT id FROM tag WHERE name = $name);
            """;
        command.Parameters.AddWithValue("$name", normalized);
        command.Parameters.AddWithValue("$clipId", clipId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<FilterSummary> GetFilterSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        var total = Convert.ToInt32(
            await ScalarAsync(connection, "SELECT COUNT(*) FROM clip_item;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);
        var favorites = Convert.ToInt32(
            await ScalarAsync(connection, "SELECT COUNT(*) FROM clip_item WHERE favorite = 1;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);

        var typeCounts = new Dictionary<ClipType, int>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT type, COUNT(*) FROM clip_item GROUP BY type;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                typeCounts[ClipTypeExtensions.FromStorageValue(reader.GetString(0))] = (int)reader.GetInt64(1);
            }
        }

        var tags = new List<TagCount>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT t.name, t.color, COUNT(ct.clip_id)
                FROM tag t
                JOIN clip_tag ct ON ct.tag_id = t.id
                GROUP BY t.id
                ORDER BY COUNT(ct.clip_id) DESC, t.name;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tags.Add(new TagCount(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    (int)reader.GetInt64(2)));
            }
        }

        var sources = new List<SourceCount>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT source_app, COUNT(*)
                FROM clip_item
                WHERE source_app IS NOT NULL AND source_app <> ''
                GROUP BY source_app
                ORDER BY COUNT(*) DESC, source_app
                LIMIT 12;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sources.Add(new SourceCount(reader.GetString(0), (int)reader.GetInt64(1)));
            }
        }

        var projects = new List<ProjectCount>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT project, COUNT(*)
                FROM clip_item
                WHERE project IS NOT NULL AND project <> ''
                GROUP BY project
                ORDER BY COUNT(*) DESC, project
                LIMIT 20;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                projects.Add(new ProjectCount(reader.GetString(0), (int)reader.GetInt64(1)));
            }
        }

        var todayStart = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
        var yesterdayStart = new DateTimeOffset(DateTime.Today.AddDays(-1)).ToUnixTimeMilliseconds();
        var today = 0;
        var yesterday = 0;
        var earlier = 0;

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT
                    COALESCE(SUM(CASE WHEN created_at >= $today THEN 1 ELSE 0 END), 0),
                    COALESCE(SUM(CASE WHEN created_at >= $yesterday AND created_at < $today THEN 1 ELSE 0 END), 0),
                    COALESCE(SUM(CASE WHEN created_at < $yesterday THEN 1 ELSE 0 END), 0)
                FROM clip_item;
                """;
            command.Parameters.AddWithValue("$today", todayStart);
            command.Parameters.AddWithValue("$yesterday", yesterdayStart);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                today = (int)reader.GetInt64(0);
                yesterday = (int)reader.GetInt64(1);
                earlier = (int)reader.GetInt64(2);
            }
        }

        return new FilterSummary(total, favorites, typeCounts, tags, sources, projects, today, yesterday, earlier);
    }

    private async Task<IReadOnlyList<ClipItem>> SearchCoreAsync(
        ClipQuery query,
        string? text,
        bool useFts,
        CancellationToken cancellationToken)
    {
        var sql = new StringBuilder();
        sql.Append("SELECT ").Append(ItemColumns)
            .Append(" FROM clip_item c LEFT JOIN blob b ON b.id = c.blob_id WHERE 1 = 1");

        if (useFts)
            sql.Append(" AND c.id IN (SELECT rowid FROM clip_fts WHERE clip_fts MATCH $match)");
        else if (!string.IsNullOrEmpty(text))
            sql.Append(@" AND c.text_content LIKE $like ESCAPE '\'");

        if (query.Type is { } type)
            sql.Append(" AND c.type = $type");

        if (query.FavoriteOnly)
            sql.Append(" AND c.favorite = 1");

        if (!string.IsNullOrWhiteSpace(query.SourceApp))
            sql.Append(" AND c.source_app = $source");

        if (!string.IsNullOrWhiteSpace(query.Tag))
            sql.Append(" AND c.id IN (SELECT ct.clip_id FROM clip_tag ct JOIN tag t ON t.id = ct.tag_id WHERE t.name = $tag)");

        if (query.Since is not null)
            sql.Append(" AND c.created_at >= $since");

        if (query.Until is not null)
            sql.Append(" AND c.created_at < $until");

        if (!string.IsNullOrWhiteSpace(query.Project))
            sql.Append(" AND c.project = $project");

        sql.Append(" ORDER BY c.last_seen_at DESC, c.id DESC LIMIT $limit;");

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql.ToString();

        if (useFts)
            command.Parameters.AddWithValue("$match", BuildFtsQuery(text!));
        else if (!string.IsNullOrEmpty(text))
            command.Parameters.AddWithValue("$like", $"%{EscapeLike(text!)}%");

        if (query.Type is { } typeValue)
            command.Parameters.AddWithValue("$type", typeValue.ToStorageValue());

        if (!string.IsNullOrWhiteSpace(query.SourceApp))
            command.Parameters.AddWithValue("$source", query.SourceApp);

        if (!string.IsNullOrWhiteSpace(query.Tag))
            command.Parameters.AddWithValue("$tag", query.Tag);

        if (query.Since is { } since)
            command.Parameters.AddWithValue("$since", since.ToUnixTimeMilliseconds());

        if (query.Until is { } until)
            command.Parameters.AddWithValue("$until", until.ToUnixTimeMilliseconds());

        if (!string.IsNullOrWhiteSpace(query.Project))
            command.Parameters.AddWithValue("$project", query.Project);

        command.Parameters.AddWithValue("$limit", query.Limit <= 0 ? 200 : Math.Min(query.Limit, 2000));

        var items = new List<ClipItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            items.Add(Map(reader));

        return items;
    }

    private ClipItem Map(SqliteDataReader reader)
    {
        var blobRelativePath = reader.IsDBNull(14) ? null : reader.GetString(14);
        var thumbRelativePath = reader.IsDBNull(15) ? null : reader.GetString(15);
        var tagsRaw = reader.IsDBNull(16) ? null : reader.GetString(16);
        var project = reader.IsDBNull(17) ? null : reader.GetString(17);

        var tags = string.IsNullOrEmpty(tagsRaw)
            ? Array.Empty<string>()
            : tagsRaw.Split('\u001F', StringSplitOptions.RemoveEmptyEntries)
                .OrderBy(tag => tag, StringComparer.Ordinal)
                .ToArray();

        return new ClipItem
        {
            Id = reader.GetInt64(0),
            Type = ClipTypeExtensions.FromStorageValue(reader.GetString(1)),
            ContentHash = reader.GetString(2),
            Title = reader.GetString(3),
            BlobId = reader.IsDBNull(4) ? null : reader.GetString(4),
            TextContent = reader.IsDBNull(5) ? null : reader.GetString(5),
            SourceApp = reader.IsDBNull(6) ? null : reader.GetString(6),
            SourceTitle = reader.IsDBNull(7) ? null : reader.GetString(7),
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8)),
            LastSeenAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(9)),
            HitCount = (int)reader.GetInt64(10),
            Favorite = reader.GetInt64(11) != 0,
            MetaJson = reader.IsDBNull(12) ? null : reader.GetString(12),
            SizeLabel = reader.IsDBNull(13) ? null : reader.GetString(13),
            BlobRelativePath = blobRelativePath,
            ThumbRelativePath = thumbRelativePath,
            BlobPath = blobRelativePath is null ? null : _paths.Resolve(blobRelativePath),
            ThumbPath = thumbRelativePath is null ? null : _paths.Resolve(thumbRelativePath),
            Tags = tags,
            Project = project
        };
    }

    private static async Task EnsureProjectColumnAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var hasProject = false;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(clip_item);";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (string.Equals(reader.GetString(1), "project", StringComparison.OrdinalIgnoreCase))
                {
                    hasProject = true;
                    break;
                }
            }
        }

        if (!hasProject)
        {
            await ExecuteAsync(
                connection,
                "ALTER TABLE clip_item ADD COLUMN project TEXT NULL;",
                cancellationToken).ConfigureAwait(false);
        }

        await ExecuteAsync(
            connection,
            "CREATE INDEX IF NOT EXISTS ix_clip_project ON clip_item(project);",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA busy_timeout=3000;";
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static void AddNullable(SqliteCommand command, string name, string? value) =>
        command.Parameters.AddWithValue(name, (object?)value ?? DBNull.Value);

    private static void AddNullable(SqliteCommand command, string name, int? value) =>
        command.Parameters.AddWithValue(name, (object?)value ?? DBNull.Value);

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> EnsureFtsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var tokenizer = await DetectFtsTokenizerAsync(connection, cancellationToken).ConfigureAwait(false);
        var created = false;

        if (tokenizer is null)
        {
            tokenizer = await TryCreateFtsAsync(connection, cancellationToken).ConfigureAwait(false);
            created = tokenizer is not null;
        }

        if (tokenizer is not null)
        {
            await ExecuteAsync(connection, SqliteSchema.CreateTriggers, cancellationToken).ConfigureAwait(false);
            if (created)
                await ExecuteAsync(connection, SqliteSchema.RebuildFts, cancellationToken).ConfigureAwait(false);
        }

        return tokenizer;
    }

    private static async Task<string?> DetectFtsTokenizerAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'clip_fts' LIMIT 1;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (value is not string sql) return null;
        return sql.Contains("trigram", StringComparison.OrdinalIgnoreCase) ? "trigram" : "unicode61";
    }

    private static async Task<string?> TryCreateFtsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteAsync(connection, SqliteSchema.CreateFtsTrigram, cancellationToken).ConfigureAwait(false);
            return "trigram";
        }
        catch (SqliteException)
        {
            // 当前 SQLite 构建不支持 trigram，退回 unicode61（搜索走 LIKE）
        }

        try
        {
            await ExecuteAsync(connection, SqliteSchema.CreateFtsUnicode, cancellationToken).ConfigureAwait(false);
            return "unicode61";
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private static string BuildFtsQuery(string text) =>
        "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private long GetDatabaseBytes()
    {
        long total = 0;
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _paths.DatabasePath + suffix;
            try
            {
                if (File.Exists(path)) total += new FileInfo(path).Length;
            }
            catch
            {
                // 忽略统计失败
            }
        }

        return total;
    }
}
