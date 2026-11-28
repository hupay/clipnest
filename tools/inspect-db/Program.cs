using System.IO;
using Microsoft.Data.Sqlite;

var dbPath = args.Length > 0
    ? args[0]
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipNest", "db", "clip.db");

Console.WriteLine($"DB: {dbPath}");
if (!File.Exists(dbPath))
{
    Console.WriteLine("DB not found");
    return 1;
}

using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
connection.Open();

using (var command = connection.CreateCommand())
{
    command.CommandText = """
        SELECT id, type, title, content_hash, blob_id, length(text_content),
               source_app, created_at, project, meta_json, substr(text_content, 1, 160)
        FROM clip_item
        ORDER BY id DESC
        LIMIT 20;
        """;
    using var reader = command.ExecuteReader();
    while (reader.Read())
    {
        Console.WriteLine(
            $"ITEM id={reader[0]} type={reader[1]} title={reader[2]} hash={reader[3]} blob={reader[4]} textLen={reader[5]} source={reader[6]} created={reader[7]} project={reader[8]}");
        Console.WriteLine($"  meta={reader[9]}");
        Console.WriteLine($"  text={reader[10]}");
    }
}

using (var command = connection.CreateCommand())
{
    command.CommandText = "SELECT id, mime, path, bytes, width, height, thumb_path FROM blob;";
    using var reader = command.ExecuteReader();
    while (reader.Read())
    {
        Console.WriteLine($"BLOB id={reader[0]} mime={reader[1]} path={reader[2]} bytes={reader[3]} w={reader[4]} h={reader[5]} thumb={reader[6]}");
    }
}

return 0;
