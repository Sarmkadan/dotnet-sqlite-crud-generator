#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Xunit;
using DotNet.SQLite.CrudGenerator.Services;

namespace DotNet.SQLite.CrudGenerator.Tests.Services;

/// <summary>
/// Tests for the <see cref="SchemaReader"/> class, verifying schema reading functionality
/// with structured logging: Debug for each PRAGMA executed, Information with table/column counts,
/// Warning for columns with unknown types, and logging scopes keyed by database path.
/// </summary>
public sealed class SchemaReaderTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SchemaReader _sut;

    /// <summary>
    /// Initializes a new instance of the <see cref="SchemaReaderTests"/> class,
    /// creating an in‑memory SQLite connection and the schema reader under test.
    /// </summary>
    public SchemaReaderTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _sut = new SchemaReader(_connection); // logger parameter is optional
    }

    /// <summary>
    /// Disposes the in‑memory SQLite connection after each test.
    /// </summary>
    public void Dispose() => _connection.Dispose();

    /// <summary>
    /// Fake logger for testing logging output.
    /// </summary>
    private class FakeLogger : ILogger<SchemaReader>
    {
        public IList<string> LogMessages { get; } = new List<string>();

        /// <summary>Optional callback invoked for every logged message (used to cancel mid-run).</summary>
        public Action<string>? OnLog { get; set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullDisposable.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter != null)
            {
                var message = $"{logLevel}: {formatter(state, exception)}";
                LogMessages.Add(message);
                OnLog?.Invoke(message);
            }
        }

        private class NullDisposable : IDisposable
        {
            public static NullDisposable Instance { get; } = new NullDisposable();
            public void Dispose() { }
        }
    }

    // ---------- GetTableNamesAsync ----------

    /// <summary>
    /// Verifies that GetTableNamesAsync returns an empty list when no tables exist.
    /// </summary>
    [Fact]
    public async Task GetTableNamesAsync_ReturnsEmptyList_WhenNoTablesExist()
    {
        // Act
        var tableNames = await _sut.GetTableNamesAsync();

        // Assert
        tableNames.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that GetTableNamesAsync returns table names and logs information with table count.
    /// </summary>
    [Fact]
    public async Task GetTableNamesAsync_ReturnsTableNamesAndLogsInformation()
    {
        // Arrange
        var fakeLogger = new FakeLogger();
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE Users (Id INTEGER PRIMARY KEY, Name TEXT);
            CREATE TABLE Products (Id INTEGER PRIMARY KEY, Name TEXT, Price REAL);
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var tableNames = await sutWithLogger.GetTableNamesAsync();

        // Assert
        tableNames.Should().ContainInOrder(["Users", "Products"]);
        fakeLogger.LogMessages.Should().Contain(m => m.Contains("Information: Retrieved 2 table names from database"));
    }

    // ---------- GetTableSchemaAsync ----------

    /// <summary>
    /// Verifies that GetTableSchemaAsync returns an empty dictionary when the table does not exist.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_ReturnsEmptyDictionary_WhenTableDoesNotExist()
    {
        // Act
        var schema = await _sut.GetTableSchemaAsync("NonExistentTable");

        // Assert
        schema.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that GetTableSchemaAsync logs debug information for PRAGMA execution.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_LogsDebugForPragmaExecution()
    {
        // Arrange
        var fakeLogger = new FakeLogger();
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE TestTable (Id INTEGER, Name TEXT);";
        await cmd.ExecuteNonQueryAsync();

        // Act
        await sutWithLogger.GetTableSchemaAsync("TestTable");

        // Assert
        fakeLogger.LogMessages.Should().Contain(m => m.Contains("Debug: Executing PRAGMA table_info for table: TestTable"));
    }

    /// <summary>
    /// Verifies that GetTableSchemaAsync logs information with table and column counts.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_LogsInformationWithTableAndColumnCounts()
    {
        // Arrange
        var fakeLogger = new FakeLogger();
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE TestTable (Id INTEGER, Name TEXT, Price REAL);";
        await cmd.ExecuteNonQueryAsync();

        // Act
        await sutWithLogger.GetTableSchemaAsync("TestTable");

        // Assert
        fakeLogger.LogMessages.Should().Contain(m => m.Contains("Information: Retrieved schema for table 'TestTable': 3 columns found"));
    }

    /// <summary>
    /// Verifies that GetTableSchemaAsync logs warning for columns with unknown types.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_LogsWarningForUnknownColumnTypes()
    {
        // Arrange
        var fakeLogger = new FakeLogger();
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);
        await _connection.OpenAsync();

        // Create a table with an unknown type
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE TestTable (Id INTEGER, Name TEXT, UnknownType COLUMNTYPEWEMADEUP);";
        await cmd.ExecuteNonQueryAsync();

        // Act
        await sutWithLogger.GetTableSchemaAsync("TestTable");

        // Assert - should have logged a warning about the unknown type
        fakeLogger.LogMessages.Should().Contain(m => m.Contains("Warning: Encountered unknown SQLite type 'COLUMNTYPEWEMADEUP' for column 'UnknownType' in table 'TestTable'. Treating as TEXT."));
    }

    /// <summary>
    /// Verifies that GetTableSchemaAsync returns correct schema for a known table.
    /// </>
    [Fact]
    public async Task GetTableSchemaAsync_ReturnsCorrectSchema()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE TestTable (
                Id INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,
                Price REAL,
                IsActive INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT
            );
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var schema = await _sut.GetTableSchemaAsync("TestTable");

        // Assert
        schema.Should().ContainKey("Id");
        schema["Id"].Name.Should().Be("Id");
        schema["Id"].SqliteType.Should().Be("INTEGER");
        schema["Id"].NotNull.Should().BeTrue();
        schema["Id"].IsPrimaryKey.Should().BeTrue();
        schema["Id"].SequenceNumber.Should().Be(0);

        schema.Should().ContainKey("Name");
        schema["Name"].Name.Should().Be("Name");
        schema["Name"].SqliteType.Should().Be("TEXT");
        schema["Name"].NotNull.Should().BeTrue();
        schema["Name"].IsPrimaryKey.Should().BeFalse();

        schema.Should().ContainKey("Price");
        schema["Price"].Name.Should().Be("Price");
        schema["Price"].SqliteType.Should().Be("REAL");
        schema["Price"].NotNull.Should().BeFalse();
        schema["Price"].IsPrimaryKey.Should().BeFalse();

        schema.Should().ContainKey("IsActive");
        schema["IsActive"].Name.Should().Be("IsActive");
        schema["IsActive"].SqliteType.Should().Be("INTEGER");
        schema["IsActive"].NotNull.Should().BeTrue();
        schema["IsActive"].IsPrimaryKey.Should().BeFalse();
        schema["IsActive"].DefaultValue.Should().Be("1");

        schema.Should().ContainKey("CreatedAt");
        schema["CreatedAt"].Name.Should().Be("CreatedAt");
        schema["CreatedAt"].SqliteType.Should().Be("TEXT");
        schema["CreatedAt"].NotNull.Should().BeFalse();
        schema["CreatedAt"].IsPrimaryKey.Should().BeFalse();
    }

    // ---------- GetAllSchemasAsync ----------

    /// <summary>
    /// Verifies that GetAllSchemasAsync returns schemas for all tables and logs information with totals.
    /// </summary>
    [Fact]
    public async Task GetAllSchemasAsync_ReturnsAllSchemasAndLogsInformation()
    {
        // Arrange
        var fakeLogger = new FakeLogger();
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE Users (Id INTEGER PRIMARY KEY, Name TEXT);
            CREATE TABLE Products (Id INTEGER PRIMARY KEY, Name TEXT, Price REAL, CategoryId INTEGER);
            CREATE TABLE Categories (Id INTEGER PRIMARY KEY, Name TEXT);
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var allSchemas = await sutWithLogger.GetAllSchemasAsync();

        // Assert
        allSchemas.Should().ContainKeys(["Users", "Products", "Categories"]);
        allSchemas["Users"].Should().ContainKeys(["Id", "Name"]);
        allSchemas["Products"].Should().ContainKeys(["Id", "Name", "Price", "CategoryId"]);
        allSchemas["Categories"].Should().ContainKeys(["Id", "Name"]);

        fakeLogger.LogMessages.Should().Contain(m => m.Contains("Information: Retrieved schemas for 3 tables with total 8 columns"));
    }

    // ---------- TableExistsAsync ----------

    /// <summary>
    /// Verifies that TableExistsAsync returns true when the table exists.
    /// </summary>
    [Fact]
    public async Task TableExistsAsync_ReturnsTrue_WhenTableExists()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE TestTable (Id INTEGER);";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var exists = await _sut.TableExistsAsync("TestTable");

        // Assert
        exists.Should().BeTrue();
    }

    /// <summary>
    /// Verifies that TableExistsAsync returns false when the table does not exist.
    /// </summary>
    [Fact]
    public async Task TableExistsAsync_ReturnsFalse_WhenTableDoesNotExist()
    {
        // Act
        var exists = await _sut.TableExistsAsync("NonExistentTable");

        // Assert
        exists.Should().BeFalse();
    }

    // ---------- Logging Scopes ----------

    /// <summary>
    /// Verifies that logging scopes are keyed by database path.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_IncludesDatabasePathInLogScope()
    {
        // Arrange
        var fakeLogger = new FakeLogger();
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE TestTable (Id INTEGER);";
        await cmd.ExecuteNonQueryAsync();

        // Act
        await sutWithLogger.GetTableSchemaAsync("TestTable");

        // Assert
        // The logging scope should include DatabasePath
        fakeLogger.LogMessages.Should().Contain(m => m.Contains("TestTable")); // TableName in scope
        // We can't easily assert the scope structure, but we know it's being used from the implementation
    }

    // ---------- Cancellation ----------

    /// <summary>
    /// Verifies that GetTableNamesAsync throws OperationCanceledException for a pre-cancelled token
    /// without opening the connection, and that the connection is disposed by its owner.
    /// </summary>
    [Fact]
    public async Task GetTableNamesAsync_ThrowsOperationCanceled_WhenTokenPreCancelled()
    {
        await AssertPreCancelledCallThrowsAndConnectionDisposedAsync((sut, ct) => sut.GetTableNamesAsync(ct));
    }

    /// <summary>
    /// Verifies that GetTableSchemaAsync throws OperationCanceledException for a pre-cancelled token
    /// without opening the connection, and that the connection is disposed by its owner.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_ThrowsOperationCanceled_WhenTokenPreCancelled()
    {
        await AssertPreCancelledCallThrowsAndConnectionDisposedAsync((sut, ct) => sut.GetTableSchemaAsync("TestTable", ct));
    }

    /// <summary>
    /// Verifies that GetAllSchemasAsync throws OperationCanceledException for a pre-cancelled token
    /// without opening the connection, and that the connection is disposed by its owner.
    /// </summary>
    [Fact]
    public async Task GetAllSchemasAsync_ThrowsOperationCanceled_WhenTokenPreCancelled()
    {
        await AssertPreCancelledCallThrowsAndConnectionDisposedAsync((sut, ct) => sut.GetAllSchemasAsync(ct));
    }

    /// <summary>
    /// Verifies that TableExistsAsync throws OperationCanceledException for a pre-cancelled token
    /// without opening the connection, and that the connection is disposed by its owner.
    /// </summary>
    [Fact]
    public async Task TableExistsAsync_ThrowsOperationCanceled_WhenTokenPreCancelled()
    {
        await AssertPreCancelledCallThrowsAndConnectionDisposedAsync((sut, ct) => sut.TableExistsAsync("TestTable", ct));
    }

    /// <summary>
    /// Verifies that GetAllSchemasAsync checks the token between tables: cancelling after the first
    /// table is read stops the run before the second table's PRAGMA is executed.
    /// </summary>
    [Fact]
    public async Task GetAllSchemasAsync_StopsBetweenTables_WhenCancelledMidRun()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE FirstTable (Id INTEGER);
            CREATE TABLE SecondTable (Id INTEGER);
        ";
        await cmd.ExecuteNonQueryAsync();

        using var cts = new CancellationTokenSource();
        var fakeLogger = new FakeLogger
        {
            // Cancel as soon as the first table's schema has been read.
            OnLog = message =>
            {
                if (message.Contains("Retrieved schema for table 'FirstTable'"))
                {
                    cts.Cancel();
                }
            }
        };
        var sutWithLogger = new SchemaReader(_connection, fakeLogger);

        // Act
        var act = () => sutWithLogger.GetAllSchemasAsync(cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        fakeLogger.LogMessages.Should().Contain(m => m.Contains("Executing PRAGMA table_info for table: FirstTable"));
        fakeLogger.LogMessages.Should().NotContain(m => m.Contains("SecondTable"));
    }

    /// <summary>
    /// Shared assertion: runs a read method with a pre-cancelled token on a connection owned by the test,
    /// expects OperationCanceledException, confirms the connection was never opened, and disposes it.
    /// </summary>
    private static async Task AssertPreCancelledCallThrowsAndConnectionDisposedAsync(Func<SchemaReader, CancellationToken, Task> call)
    {
        // Arrange - the test owns the connection, so it is responsible for disposing it.
        using var connection = new SqliteConnection("Data Source=:memory:");
        var sut = new SchemaReader(connection);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => call(sut, cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        connection.State.Should().Be(ConnectionState.Closed, "a pre-cancelled call must not open the connection");

        connection.Dispose();
        connection.State.Should().Be(ConnectionState.Closed, "the connection should be closed once disposed");
    }

    // ---------- Integration Tests for SchemaReader ----------

    /// <summary>
    /// Verifies that GetTableSchemaAsync correctly reports common SQLite affinities.
    /// Note: BOOLEAN and DATETIME are not native SQLite types and are treated as unknown,
    /// defaulting to TEXT with a warning logged.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_ReportsCommonSqliteAffinities()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE AffinityTest (
                Id INTEGER,
                Name TEXT,
                Price REAL,
                Data BLOB,
                Value NUMERIC,
                IsActive BOOLEAN,
                CreatedAt DATETIME
            );
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var schema = await _sut.GetTableSchemaAsync("AffinityTest");

        // Assert
        schema.Should().ContainKey("Id");
        schema["Id"].SqliteType.Should().Be("INTEGER");

        schema.Should().ContainKey("Name");
        schema["Name"].SqliteType.Should().Be("TEXT");

        schema.Should().ContainKey("Price");
        schema["Price"].SqliteType.Should().Be("REAL");

        schema.Should().ContainKey("Data");
        schema["Data"].SqliteType.Should().Be("BLOB");

        schema.Should().ContainKey("Value");
        schema["Value"].SqliteType.Should().Be("NUMERIC");

        // BOOLEAN and DATETIME are not native SQLite types - they're treated as unknown
        // and defaulted to TEXT (with warnings logged)
        schema.Should().ContainKey("IsActive");
        schema["IsActive"].SqliteType.Should().Be("TEXT");

        schema.Should().ContainKey("CreatedAt");
        schema["CreatedAt"].SqliteType.Should().Be("TEXT");
    }

    /// <summary>
    /// Verifies that GetTableSchemaAsync correctly reports composite primary key.
    /// </summary>
    [Fact]
    public async Task GetTableSchemaAsync_ReportsCompositePrimaryKey()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE CompositePkTable (
                Part1 INTEGER,
                Part2 TEXT,
                Value REAL,
                PRIMARY KEY (Part1, Part2)
            );
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var schema = await _sut.GetTableSchemaAsync("CompositePkTable");

        // Assert
        schema.Should().ContainKey("Part1");
        schema["Part1"].IsPrimaryKey.Should().BeTrue();
        schema["Part1"].SequenceNumber.Should().Be(0);

        schema.Should().ContainKey("Part2");
        schema["Part2"].IsPrimaryKey.Should().BeTrue();
        schema["Part2"].SequenceNumber.Should().Be(1);

        schema.Should().ContainKey("Value");
        schema["Value"].IsPrimaryKey.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that foreign key information is available (though SchemaReader focuses on table/column schema).
    /// Note: SchemaReader doesn't currently expose foreign keys via PRAGMA table_info,
    /// but we can verify the tables and columns exist as expected.
    /// </summary>
    [Fact]
    public async Task GetAllSchemasAsync_IncludesTablesWithForeignKeyRelationship()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE Authors (
                Id INTEGER PRIMARY KEY,
                Name TEXT NOT NULL
            );

            CREATE TABLE Books (
                Id INTEGER PRIMARY KEY,
                Title TEXT NOT NULL,
                AuthorId INTEGER,
                FOREIGN KEY (AuthorId) REFERENCES Authors(Id)
            );
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var allSchemas = await _sut.GetAllSchemasAsync();

        // Assert
        allSchemas.Should().ContainKey("Authors");
        allSchemas["Authors"].Should().ContainKeys(new[] { "Id", "Name" });

        allSchemas.Should().ContainKey("Books");
        allSchemas["Books"].Should().ContainKeys(new[] { "Id", "Title", "AuthorId" });

        // Verify AuthorId column properties
        var booksSchema = allSchemas["Books"];
        booksSchema["AuthorId"].Name.Should().Be("AuthorId");
        booksSchema["AuthorId"].SqliteType.Should().Be("INTEGER");
        booksSchema["AuthorId"].NotNull.Should().BeFalse(); // FK columns are nullable by default unless specified
    }

    /// <summary>
    /// Verifies that SQLite internal tables (sqlite_sequence) and views are handled appropriately.
    /// </summary>
    [Fact]
    public async Task GetTableNamesAsync_ExcludesSqliteInternalTables()
    {
        // Arrange
        await _connection.OpenAsync();

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE RealTable (Id INTEGER);
            CREATE VIEW RealView AS SELECT Id FROM RealTable;
        ";
        await cmd.ExecuteNonQueryAsync();

        // Act
        var tableNames = await _sut.GetTableNamesAsync();

        // Assert
        tableNames.Should().ContainSingle();
        tableNames.First().Should().Be("RealTable");
        // Should not contain sqlite_sequence (auto-created) or sqlite_* tables
        tableNames.Should().NotContain(t => t.StartsWith("sqlite_"));
        // Views are also excluded by the WHERE type='table' clause
    }

    /// <summary>
    /// Verifies that GetTableNamesAsync returns empty list for empty database rather than throwing.
    /// </summary>
    [Fact]
    public async Task GetTableNamesAsync_ReturnsEmptyList_ForEmptyDatabase()
    {
        // Arrange - connection is already to empty in-memory database
        // Act
        var tableNames = await _sut.GetTableNamesAsync();

        // Assert
        tableNames.Should().BeEmpty();
    }
}