using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ChurchReader.Server.Data;

public interface ISqliteConnectionFactory
{
    string DatabasePath { get; }
    SqliteConnection CreateConnection();
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;

    public string DatabasePath { get; }

    public SqliteConnectionFactory(IOptions<ChurchReaderOptions> options, IHostEnvironment environment)
        : this(ResolveDatabasePath(options.Value.DatabasePath, environment.ContentRootPath))
    {
    }

    public SqliteConnectionFactory(string databasePath)
    {
        DatabasePath = databasePath;

        if (!string.Equals(databasePath, ":memory:", StringComparison.OrdinalIgnoreCase) &&
            !databasePath.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase))
        {
            var fullPath = Path.GetFullPath(databasePath);
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            DatabasePath = fullPath;
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = fullPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared,
                ForeignKeys = true
            }.ToString();
        }
        else
        {
            _connectionString = databasePath.Contains('=')
                ? databasePath
                : $"Data Source={databasePath};Foreign Keys=True;";
        }
    }

    private static string ResolveDatabasePath(string configuredPath, string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath) ||
            string.Equals(configuredPath, ":memory:", StringComparison.OrdinalIgnoreCase) ||
            configuredPath.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        // Resolve relative DB paths against ContentRootPath so Windows Services never write under System32
        return Path.Combine(contentRootPath, configuredPath);
    }

    public SqliteConnection CreateConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return conn;
    }
}
