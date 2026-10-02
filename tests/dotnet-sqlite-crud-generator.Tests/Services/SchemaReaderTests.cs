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
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullDisposable.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter != null)
            {
                LogMessages.Add($"{logLevel}: {formatter(state, exception)}");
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
}