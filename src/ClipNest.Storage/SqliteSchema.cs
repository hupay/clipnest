namespace ClipNest.Storage;

internal static class SqliteSchema
{
    public const int Version = 3;

    public const string CreateTables = """
        CREATE TABLE IF NOT EXISTS blob (
            id          TEXT PRIMARY KEY,
            mime        TEXT NOT NULL,
            path        TEXT NOT NULL,
            bytes       INTEGER NOT NULL,
            width       INTEGER NULL,
            height      INTEGER NULL,
            thumb_path  TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS clip_item (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            type          TEXT NOT NULL,
            content_hash  TEXT NOT NULL,
            title         TEXT NOT NULL,
            blob_id       TEXT NULL,
            text_content  TEXT NULL,
            source_app    TEXT NULL,
            source_title  TEXT NULL,
            created_at    INTEGER NOT NULL,
            last_seen_at  INTEGER NOT NULL,
            hit_count     INTEGER NOT NULL DEFAULT 0,
            favorite      INTEGER NOT NULL DEFAULT 0,
            meta_json     TEXT NULL,
            size_label    TEXT NULL,
            project       TEXT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS ux_clip_hash ON clip_item(content_hash);
        CREATE INDEX IF NOT EXISTS ix_clip_created ON clip_item(created_at DESC);
        CREATE INDEX IF NOT EXISTS ix_clip_last_seen ON clip_item(last_seen_at DESC);
        CREATE INDEX IF NOT EXISTS ix_clip_type ON clip_item(type);

        CREATE TABLE IF NOT EXISTS tag (
            id      INTEGER PRIMARY KEY AUTOINCREMENT,
            name    TEXT NOT NULL UNIQUE,
            color   TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS clip_tag (
            clip_id  INTEGER NOT NULL,
            tag_id   INTEGER NOT NULL,
            PRIMARY KEY (clip_id, tag_id)
        );

        CREATE INDEX IF NOT EXISTS ix_clip_tag_tag ON clip_tag(tag_id);
        """;

    public const string CreateFtsTrigram = """
        CREATE VIRTUAL TABLE IF NOT EXISTS clip_fts USING fts5(
            text_content,
            content='clip_item',
            content_rowid='id',
            tokenize='trigram'
        );
        """;

    public const string CreateFtsUnicode = """
        CREATE VIRTUAL TABLE IF NOT EXISTS clip_fts USING fts5(
            text_content,
            content='clip_item',
            content_rowid='id',
            tokenize='unicode61'
        );
        """;

    public const string CreateTriggers = """
        CREATE TRIGGER IF NOT EXISTS clip_ai AFTER INSERT ON clip_item BEGIN
            INSERT INTO clip_fts(rowid, text_content) VALUES (new.id, new.text_content);
        END;

        CREATE TRIGGER IF NOT EXISTS clip_ad AFTER DELETE ON clip_item BEGIN
            INSERT INTO clip_fts(clip_fts, rowid, text_content) VALUES ('delete', old.id, old.text_content);
        END;

        CREATE TRIGGER IF NOT EXISTS clip_au AFTER UPDATE OF text_content ON clip_item BEGIN
            INSERT INTO clip_fts(clip_fts, rowid, text_content) VALUES ('delete', old.id, old.text_content);
            INSERT INTO clip_fts(rowid, text_content) VALUES (new.id, new.text_content);
        END;
        """;

    public const string RebuildFts = "INSERT INTO clip_fts(clip_fts) VALUES ('rebuild');";
}
