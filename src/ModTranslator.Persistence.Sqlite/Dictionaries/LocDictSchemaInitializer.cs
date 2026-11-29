using Microsoft.Data.Sqlite;

namespace ModTranslator.Persistence.Sqlite.Dictionaries;

/// <summary>
/// Opens and initializes portable <c>.locdict</c> SQLite databases with WAL concurrency,
/// <c>unicode61</c> full-text search, bounded <c>trigram</c> search (&lt;= 256 chars, excluding <c>BOOK:DESC</c>),
/// and pre-aggregated N5 <c>dict_term_stats</c>.
/// </summary>
public static class LocDictSchemaInitializer
{
    #region Connection & Initialization

    /// <summary>Opens or creates a <c>.locdict</c> SQLite database and initializes its schema.</summary>
    public static SqliteConnection OpenAndInitialize(string dictPath, bool readOnly = false)
    {
        string fullPath = Path.GetFullPath(dictPath);
        if (!readOnly)
        {
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
        }

        string mode = readOnly ? "ReadOnly" : "ReadWriteCreate";
        SqliteConnection conn = new($"Data Source={fullPath};Mode={mode};Pooling=False");
        conn.Open();

        if (!readOnly)
        {
            ApplyPragmas(conn);
            ExecuteSql(conn, SchemaDdl);
        }

        return conn;
    }

    private static void ApplyPragmas(SqliteConnection conn) => ExecuteSql(conn, """
        PRAGMA journal_mode = WAL;
        PRAGMA synchronous = NORMAL;
        PRAGMA foreign_keys = ON;
        PRAGMA busy_timeout = 5000;
        PRAGMA temp_store = MEMORY;
        """);

    private static void ExecuteSql(SqliteConnection conn, string sql)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    #endregion

    #region Schema DDL

    private const string SchemaDdl = """
        CREATE TABLE IF NOT EXISTS dict_meta (
            dict_id             TEXT PRIMARY KEY,
            display_name        TEXT NOT NULL,
            game_id             TEXT NOT NULL DEFAULT 'skyrimse',
            source_locale       TEXT NOT NULL DEFAULT 'en',
            target_locale       TEXT NOT NULL DEFAULT 'es',
            tier_kind           TEXT NOT NULL DEFAULT 'COMMUNITY'
                                CHECK (tier_kind IN ('PERSONAL', 'COMMUNITY', 'OFFICIAL_BASE', 'WORKSPACE_HISTORY')),
            version             TEXT NOT NULL DEFAULT '1.0.0',
            author              TEXT NOT NULL DEFAULT '',
            description         TEXT NOT NULL DEFAULT '',
            schema_version      INTEGER NOT NULL DEFAULT 1,
            created_at_utc      TEXT NOT NULL,
            updated_at_utc      TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS dict_sources (
            source_id           INTEGER PRIMARY KEY AUTOINCREMENT,
            container_name      TEXT NOT NULL,
            source_kind         TEXT NOT NULL
                                CHECK (source_kind IN ('BASE_GAME_BSA', 'PLUGIN_PAIR', 'LOCPROJ_APPROVED', 'JSON_IMPORT', 'TSV_IMPORT', 'TMX_IMPORT')),
            source_sha256       TEXT NOT NULL DEFAULT '',
            entry_count         INTEGER NOT NULL DEFAULT 0,
            harvested_at_utc    TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS dict_entries (
            entry_id            INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id           INTEGER REFERENCES dict_sources(source_id) ON DELETE SET NULL,
            form_key            TEXT NOT NULL DEFAULT '',
            record_sig          TEXT NOT NULL DEFAULT '',
            subrecord_sig       TEXT NOT NULL DEFAULT '',
            semantic_domain     TEXT NOT NULL DEFAULT 'GENERAL'
                                CHECK (semantic_domain IN ('ITEMS', 'NAMES_ACTORS', 'PLACES', 'MAGIC_PERKS', 'DIALOGUE_QUESTS', 'UI_SCRIPTS', 'GENERAL')),
            source_text         TEXT NOT NULL,
            source_norm         TEXT NOT NULL,
            source_norm_hash    TEXT NOT NULL,
            structural_skeleton TEXT NOT NULL DEFAULT '',
            structural_hash     TEXT NOT NULL DEFAULT '',
            target_text         TEXT NOT NULL,
            occurrence_count    INTEGER NOT NULL DEFAULT 1,
            quality_weight      REAL NOT NULL DEFAULT 1.0,
            UNIQUE (form_key, record_sig, subrecord_sig, source_norm_hash, target_text)
        );

        CREATE INDEX IF NOT EXISTS idx_de_identity      ON dict_entries (form_key, record_sig, subrecord_sig, source_norm_hash);
        CREATE INDEX IF NOT EXISTS idx_de_domain_hash   ON dict_entries (semantic_domain, source_norm_hash);
        CREATE INDEX IF NOT EXISTS idx_de_global_hash   ON dict_entries (source_norm_hash);
        CREATE INDEX IF NOT EXISTS idx_de_struct_hash   ON dict_entries (semantic_domain, structural_hash);
        CREATE INDEX IF NOT EXISTS idx_de_struct_global ON dict_entries (structural_hash);

        CREATE VIRTUAL TABLE IF NOT EXISTS dict_entries_fts USING fts5(
            source_text,
            target_text,
            content='dict_entries',
            content_rowid='entry_id',
            tokenize='unicode61 remove_diacritics 1'
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS dict_entries_trigram_fts USING fts5(
            source_text,
            tokenize='trigram'
        );

        CREATE TABLE IF NOT EXISTS dict_term_stats (
            term_stat_id        INTEGER PRIMARY KEY AUTOINCREMENT,
            semantic_domain     TEXT NOT NULL,
            ngram_len           INTEGER NOT NULL CHECK (ngram_len BETWEEN 1 AND 5),
            source_term_norm    TEXT NOT NULL,
            source_term_display TEXT NOT NULL,
            target_term         TEXT NOT NULL,
            support_count       INTEGER NOT NULL,
            total_domain_count  INTEGER NOT NULL,
            stability_ratio     REAL NOT NULL,
            shannon_entropy     REAL NOT NULL DEFAULT 0.0,
            UNIQUE (semantic_domain, source_term_norm, target_term)
        );

        CREATE INDEX IF NOT EXISTS idx_dts_lookup ON dict_term_stats (source_term_norm, semantic_domain, stability_ratio DESC);
        """;

    #endregion
}
