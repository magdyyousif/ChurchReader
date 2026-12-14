using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data;

public sealed class DatabaseMigrator(ISqliteConnectionFactory connectionFactory)
{
    private static readonly object MigrationLock = new();
    private static readonly (int Version, string Name, string Sql)[] Migrations =
    [
        (1, "InitialCoreSchema", """
            CREATE TABLE IF NOT EXISTS SchemaVersion (
                Version INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,
                AppliedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Book (
                Id TEXT PRIMARY KEY,
                TitleEn TEXT NOT NULL,
                TitleAr TEXT,
                TitleCop TEXT,
                BookType TEXT NOT NULL DEFAULT 'Liturgical',
                CanonicalOrder INTEGER NOT NULL,
                DefaultColumnsJson TEXT NOT NULL DEFAULT '["en","cop","ar"]'
            );
            CREATE INDEX IF NOT EXISTS IX_Book_CanonicalOrder ON Book (CanonicalOrder, Id);

            CREATE TABLE IF NOT EXISTS Section (
                Id TEXT PRIMARY KEY,
                BookId TEXT NOT NULL REFERENCES Book(Id) ON DELETE CASCADE,
                ParentSectionId TEXT REFERENCES Section(Id) ON DELETE CASCADE,
                TitleEn TEXT NOT NULL,
                TitleAr TEXT,
                TitleCop TEXT,
                CanonicalOrder INTEGER NOT NULL,
                SlotKey TEXT,
                LiturgicalRuleJson TEXT,
                IsPinnedQuickJump INTEGER NOT NULL DEFAULT 0,
                SourcePageRange TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_Section_Book_Order ON Section (BookId, ParentSectionId, CanonicalOrder, Id);
            CREATE INDEX IF NOT EXISTS IX_Section_SlotKey ON Section (BookId, SlotKey);

            CREATE TABLE IF NOT EXISTS Chunk (
                Id TEXT PRIMARY KEY,
                SectionId TEXT NOT NULL REFERENCES Section(Id) ON DELETE CASCADE,
                CanonicalOrder INTEGER NOT NULL,
                Label TEXT,
                SpeakerRole TEXT NOT NULL DEFAULT 'None',
                IsInaudible INTEGER NOT NULL DEFAULT 0,
                IsSeasonal INTEGER NOT NULL DEFAULT 0,
                LiturgicalRuleJson TEXT,
                CrossRefSectionId TEXT REFERENCES Section(Id) ON DELETE SET NULL,
                ColumnsJson TEXT NOT NULL DEFAULT '["en","cop","ar"]',
                BlocksJson TEXT NOT NULL DEFAULT '[]'
            );
            CREATE INDEX IF NOT EXISTS IX_Chunk_Section_Order ON Chunk (SectionId, CanonicalOrder, Id);

            CREATE TABLE IF NOT EXISTS LiturgicalVariable (
                Key TEXT PRIMARY KEY,
                Description TEXT,
                Category TEXT NOT NULL DEFAULT 'Seasonal'
            );

            CREATE TABLE IF NOT EXISTS LiturgicalVariableOption (
                Id TEXT PRIMARY KEY,
                VariableKey TEXT NOT NULL REFERENCES LiturgicalVariable(Key) ON DELETE CASCADE,
                Priority INTEGER NOT NULL DEFAULT 0,
                LiturgicalRuleJson TEXT,
                ValueEn TEXT,
                ValueCop TEXT,
                ValueAr TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_LiturgicalVariableOption_Key_Priority
                ON LiturgicalVariableOption (VariableKey, Priority DESC, Id);

            CREATE TABLE IF NOT EXISTS ChurchProfile (
                Key TEXT PRIMARY KEY,
                ValueEn TEXT,
                ValueCop TEXT,
                ValueAr TEXT
            );

            CREATE TABLE IF NOT EXISTS Playlist (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Description TEXT,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS PlaylistItem (
                Id TEXT PRIMARY KEY,
                PlaylistId TEXT NOT NULL REFERENCES Playlist(Id) ON DELETE CASCADE,
                SectionId TEXT NOT NULL REFERENCES Section(Id) ON DELETE CASCADE,
                SortOrder INTEGER NOT NULL,
                IsSkipped INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_PlaylistItem_Playlist_Order
                ON PlaylistItem (PlaylistId, SortOrder, Id);

            CREATE TABLE IF NOT EXISTS LiveState (
                SingletonId INTEGER PRIMARY KEY CHECK (SingletonId = 1),
                ActiveChunkId TEXT REFERENCES Chunk(Id) ON DELETE SET NULL,
                ActivePlaylistId TEXT REFERENCES Playlist(Id) ON DELETE SET NULL,
                Mode TEXT NOT NULL DEFAULT 'Reading',
                Theme TEXT NOT NULL DEFAULT 'warm-dark',
                CopticDateOverride TEXT,
                UseVespersNextDay INTEGER NOT NULL DEFAULT 0,
                VariableOverridesJson TEXT,
                ActiveControllerId TEXT,
                ActiveControllerName TEXT,
                Revision INTEGER NOT NULL DEFAULT 1,
                UpdatedAt TEXT NOT NULL
            );

            INSERT OR IGNORE INTO LiveState (
                SingletonId, Mode, Theme, UseVespersNextDay, Revision, UpdatedAt
            ) VALUES (
                1, 'Reading', 'warm-dark', 0, 1, datetime('now')
            );
            """),
        (2, "ChunkSearchFts5", """
            CREATE VIRTUAL TABLE IF NOT EXISTS ChunkSearchFts USING fts5(
                ChunkId UNINDEXED,
                BookId UNINDEXED,
                SectionId UNINDEXED,
                BookTitle,
                SectionTitle,
                TextEn,
                TextArNormalized,
                TextCop,
                tokenize = 'unicode61 remove_diacritics 2'
            );
            """),
        (3, "LiveStateShowSilentPrayers", """
            ALTER TABLE LiveState ADD COLUMN ShowSilentPrayers INTEGER NOT NULL DEFAULT 0;
            """),
        (4, "LiveStateShowInstructions", """
            ALTER TABLE LiveState ADD COLUMN ShowInstructions INTEGER NOT NULL DEFAULT 0;
            """),
        (5, "LiveStateSeasonOverride", """
            ALTER TABLE LiveState ADD COLUMN SeasonOverride TEXT;
            """),
        (6, "LiveStateDayOfWeekOverride", """
            ALTER TABLE LiveState ADD COLUMN DayOfWeekOverride TEXT;
            """),
        (7, "SectionIsSkipped", """
            ALTER TABLE Section ADD COLUMN IsSkipped INTEGER NOT NULL DEFAULT 0;
            """),
        (8, "LiveStateActiveWindow", """
            ALTER TABLE LiveState ADD COLUMN ActiveWindowJson TEXT;
            """),
        (9, "SectionCommentary", """
            ALTER TABLE Section ADD COLUMN CommentaryEn TEXT;
            ALTER TABLE Section ADD COLUMN CommentaryAr TEXT;
            """)
    ];

    public void Migrate()
    {
        lock (MigrationLock)
        {
            MigrateCore();
        }
    }

    private void MigrateCore()
    {
        using var conn = connectionFactory.CreateConnection();

        if (!string.Equals(connectionFactory.DatabasePath, ":memory:", StringComparison.OrdinalIgnoreCase) &&
            !connectionFactory.DatabasePath.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase))
        {
            using var walCmd = conn.CreateCommand();
            walCmd.CommandText = "PRAGMA journal_mode = WAL;";
            walCmd.ExecuteNonQuery();
        }

        using (var ensureTable = conn.CreateCommand())
        {
            ensureTable.CommandText = """
                CREATE TABLE IF NOT EXISTS SchemaVersion (
                    Version INTEGER PRIMARY KEY,
                    Name TEXT NOT NULL,
                    AppliedAt TEXT NOT NULL
                );
                """;
            ensureTable.ExecuteNonQuery();
        }

        var applied = new HashSet<int>();
        using (var query = conn.CreateCommand())
        {
            query.CommandText = "SELECT Version FROM SchemaVersion;";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                applied.Add(reader.GetInt32(0));
            }
        }

        foreach (var (version, name, sql) in Migrations.OrderBy(m => m.Version))
        {
            if (applied.Contains(version))
            {
                continue;
            }

            using var tx = conn.BeginTransaction();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }

            using (var record = conn.CreateCommand())
            {
                record.Transaction = tx;
                record.CommandText = """
                    INSERT INTO SchemaVersion (Version, Name, AppliedAt)
                    VALUES ($version, $name, $appliedAt);
                    """;
                record.Parameters.AddWithValue("$version", version);
                record.Parameters.AddWithValue("$name", name);
                record.Parameters.AddWithValue("$appliedAt", DateTime.UtcNow.ToString("O"));
                record.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }
}
