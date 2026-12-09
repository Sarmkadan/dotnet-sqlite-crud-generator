#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DotNet.SQLite.CrudGenerator.Services;

/// <summary>
/// Reads SQLite database schema information with structured logging.
/// Provides methods to retrieve table and column information with detailed logging
/// for debugging, monitoring, and diagnostics.
/// </summary>
public sealed class SchemaReader
{
    private readonly SqliteConnection _connection;
    private readonly ILogger<SchemaReader>? _logger;
    private static readonly ConcurrentDictionary<string, bool> _loggedUnknownTypes = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SchemaReader"/> class.
    /// </summary>
    /// <param name="connection">The SQLite connection to read schema from.</param>
    /// <param name="logger">Optional logger for structured logging.</param>
    public SchemaReader(SqliteConnection connection, ILogger<SchemaReader>? logger = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _logger = logger;
    }

    /// <summary>
    /// Reads all table names from the database.
    /// Logs debug information for each PRAGMA executed and information with table count.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A list of table names in the database.</returns>
    public async Task<IReadOnlyList<string>> GetTableNamesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Ensure connection is open
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken);
        }

        var tableNames = new List<string>();

        await using var command = _connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var tableName = reader.GetString(0);
            // Skip SQLite internal tables
            if (!tableName.StartsWith("sqlite_"))
            {
                tableNames.Add(tableName);
            }
        }

        // Log with logging scope keyed by database path
        using (_logger?.BeginScope(new Dictionary<string, object> { ["DatabasePath"] = _connection.DataSource }))
        {
            _logger?.LogInformation("Retrieved {TableCount} table names from database", tableNames.Count);
        }

        return tableNames;
    }

    /// <summary>
    /// Reads the schema for a specific table via PRAGMA table_info.
    /// Logs debug for each PRAGMA executed, information with table/column counts,
    /// and warning for columns with unknown types.
    /// </summary>
    /// <param name="tableName">The name of the table to read schema for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A dictionary mapping column names to their schema information.</returns>
    public async Task<IReadOnlyDictionary<string, ColumnSchema>> GetTableSchemaAsync(string tableName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("Table name cannot be null, empty, or whitespace.", nameof(tableName));

        cancellationToken.ThrowIfCancellationRequested();

        // Ensure connection is open
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken);
        }

        var schema = new Dictionary<string, ColumnSchema>(StringComparer.OrdinalIgnoreCase);

        await using var command = _connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{tableName}\")";

        // Use logging scope keyed by database path
        using (_logger?.BeginScope(new Dictionary<string, object> { ["DatabasePath"] = _connection.DataSource, ["TableName"] = tableName }))
        {
            _logger?.LogDebug("Executing PRAGMA table_info for table: {TableName}", tableName);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            int columnCount = 0;

            while (await reader.ReadAsync(cancellationToken))
            {
                columnCount++;
                var cid = reader.GetInt32(0);
                var name = reader.GetString(1);
                var rawType = reader.GetString(2);
                var notNull = reader.GetInt32(3) == 1 || reader.GetInt32(5) > 0;
                var defaultValue = reader.IsDBNull(4) ? null : reader.GetString(4);
                var isPk = reader.GetInt32(5) > 0;

                // Clean up the type (remove precision/scale specifications)
                var sqliteType = CleanSqliteType(rawType);

                // Check for unknown types and log warning (once per type per session)
                if (!IsKnownSqliteType(sqliteType) && _loggedUnknownTypes.TryAdd(sqliteType, true))
                {
                    _logger?.LogWarning("Encountered unknown SQLite type '{SqliteType}' for column '{ColumnName}' in table '{TableName}'. Treating as TEXT.", sqliteType, name, tableName);
                    sqliteType = "TEXT"; // Default to TEXT for unknown types
                }

                schema[name] = new ColumnSchema
                {
                    Name = name,
                    SqliteType = sqliteType,
                    RawType = rawType,
                    NotNull = notNull,
                    DefaultValue = defaultValue,
                    IsPrimaryKey = isPk,
                    SequenceNumber = cid
                };
            }

            _logger?.LogInformation("Retrieved schema for table '{TableName}': {ColumnCount} columns found", tableName, columnCount);
        }

        return schema;
    }

    /// <summary>
    /// Reads schemas for all tables in the database.
    /// Logs debug for each PRAGMA executed, information with table/column counts,
    /// and warning for columns with unknown types.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A dictionary mapping table names to their column schemas.</returns>
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, ColumnSchema>>> GetAllSchemasAsync(CancellationToken cancellationToken = default)
    {
        var allSchemas = new Dictionary<string, IReadOnlyDictionary<string, ColumnSchema>>(StringComparer.OrdinalIgnoreCase);
        var tableNames = await GetTableNamesAsync(cancellationToken);

        foreach (var tableName in tableNames)
        {
            // Stop between tables so a cancelled request does not keep issuing PRAGMAs.
            cancellationToken.ThrowIfCancellationRequested();

            var schema = await GetTableSchemaAsync(tableName, cancellationToken);
            allSchemas[tableName] = schema;
        }

        using (_logger?.BeginScope(new Dictionary<string, object> { ["DatabasePath"] = _connection.DataSource }))
        {
            _logger?.LogInformation("Retrieved schemas for {TableCount} tables with total {ColumnCount} columns",
                tableNames.Count,
                allSchemas.Values.Sum(s => s.Count));
        }

        return allSchemas;
    }

    /// <summary>
    /// Checks if a table exists in the database.
    /// </summary>
    /// <param name="tableName">The name of the table to check.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the table exists, false otherwise.</returns>
    public async Task<bool> TableExistsAsync(string tableName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("Table name cannot be null, empty, or whitespace.", nameof(tableName));

        cancellationToken.ThrowIfCancellationRequested();

        // Ensure connection is open
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken);
        }

        await using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name = @tableName;";
        command.Parameters.AddWithValue("@tableName", tableName);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result != null && Convert.ToInt32(result) > 0;
    }

    /// <summary>
    /// Cleans up SQLite type by removing precision/scale specifications.
    /// </summary>
    /// <param name="rawType">The raw type string from PRAGMA table_info.</param>
    /// <returns>The cleaned type string.</returns>
    private static string CleanSqliteType(string rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
            return "TEXT";

        // Remove everything after the first parenthesis (precision/scale)
        var parenIndex = rawType.IndexOf('(');
        if (parenIndex >= 0)
        {
            rawType = rawType[..parenIndex];
        }

        return rawType.Trim().ToUpper(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Checks if the SQLite type is a known/common type.
    /// </summary>
    /// <param name="type">The SQLite type to check.</param>
    /// <returns>True if the type is known, false otherwise.</returns>
    private static bool IsKnownSqliteType(string type)
    {
        // Common SQLite types: https://www.sqlite.org/datatype3.html
        var knownTypes = new[] { "INTEGER", "TEXT", "REAL", "BLOB", "NUMERIC" };
        return knownTypes.Contains(type, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Describes a column's schema as retrieved from the database.
/// </summary>
public sealed class ColumnSchema
{
    /// <summary>Column name.</summary>
    public string Name { get; set; } = default!;

    /// <summary>SQLite type (cleaned, e.g., INTEGER, TEXT, REAL, BLOB, NUMERIC).</summary>
    public string SqliteType { get; set; } = default!;

    /// <summary>Raw type as returned by PRAGMA table_info (may include precision/scale).</summary>
    public string RawType { get; set; } = default!;

    /// <summary>Whether the column is NOT NULL.</summary>
    public bool NotNull { get; set; }

    /// <summary>Default value for the column, if any.</summary>
    public string? DefaultValue { get; set; }

    /// <summary>Whether the column is part of the primary key.</summary>
    public bool IsPrimaryKey { get; set; }

    /// <summary>Sequence number of the column in the table.</summary>
    public int SequenceNumber { get; set; }
}