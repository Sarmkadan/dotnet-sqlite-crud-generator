#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotNet.SQLite.CrudGenerator.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Data;

/// <summary>
/// Verifies batch deletion, transactional rollback and predicate counting against an in-memory SQLite database.
/// </summary>
public sealed class RepositoryBatchOperationsTests : IAsyncLifetime
{
    private DatabaseConnection _database = null!;
    private BatchItemRepository _repository = null!;

    /// <summary>
    /// Opens an in-memory database and creates the table used by <see cref="BatchItem"/>.
    /// </summary>
    public async Task InitializeAsync()
    {
        _database = new DatabaseConnection("Data Source=:memory:");
        await _database.OpenAsync();
        using var command = _database.Connection.CreateCommand();
        command.CommandText = @"
            CREATE TABLE BatchItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Value INTEGER NOT NULL);";
        await command.ExecuteNonQueryAsync();
        _repository = new BatchItemRepository(_database);
    }

    /// <summary>
    /// Disposes the in-memory database connection.
    /// </summary>
    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
    }

    /// <summary>
    /// Verifies that deleting 1200 IDs (more than one chunk) removes exactly those rows,
    /// returns the deleted count and updates the loaded cache.
    /// </summary>
    [Fact]
    public async Task DeleteRangeAsync_1200Ids_RemovesAllRequestedRowsAndReturnsCount()
    {
        // Arrange
        var items = await _repository.AddRangeAsync(CreateItems(1500));
        var idsToDelete = items.Take(1200).Select(i => i.Id).ToList();
        await _repository.GetAllAsync();

        // Act
        var deleted = await _repository.DeleteRangeAsync(idsToDelete);

        // Assert
        deleted.Should().Be(1200);
        (await _repository.CountAsync()).Should().Be(300);
        var remaining = (await _repository.GetAllAsync()).Select(i => i.Id).ToList();
        remaining.Should().HaveCount(300);
        remaining.Should().NotIntersectWith(idsToDelete);
    }

    /// <summary>
    /// Verifies that when a statement fails after earlier chunks were already executed,
    /// the whole batch is rolled back: no rows are deleted and the cache is unchanged.
    /// </summary>
    [Fact]
    public async Task DeleteRangeAsync_FailureInLaterChunk_LeavesNoRowsDeleted()
    {
        // Arrange
        var items = await _repository.AddRangeAsync(CreateItems(1200));
        var ids = items.Select(i => i.Id).OrderBy(id => id).ToList();
        ids.Should().Contain(1100);
        await CreateDeleteBlockerAsync(1100);
        await _repository.GetAllAsync();

        // Act
        var act = () => _repository.DeleteRangeAsync(ids);

        // Assert
        await act.Should().ThrowAsync<SqliteException>();
        (await _repository.CountAsync()).Should().Be(1200);
        (await _repository.GetAllAsync()).Should().HaveCount(1200);
    }

    /// <summary>
    /// Verifies that CountAsync with a predicate returns the number of matching rows
    /// and that the unfiltered count still reflects the whole table.
    /// </summary>
    [Fact]
    public async Task CountAsync_WithPredicate_ReturnsMatchingCount()
    {
        // Arrange
        await _repository.AddRangeAsync(CreateItems(10));

        // Act
        var evenCount = await _repository.CountAsync(item => item.Value % 2 == 0);
        var noneCount = await _repository.CountAsync(item => item.Value < 0);
        var totalCount = await _repository.CountAsync();

        // Assert
        evenCount.Should().Be(5);
        noneCount.Should().Be(0);
        totalCount.Should().Be(10);
    }

    /// <summary>
    /// Creates a trigger that aborts any DELETE of the row with the given ID.
    /// </summary>
    /// <param name="blockedId">The ID whose deletion must fail.</param>
    private async Task CreateDeleteBlockerAsync(int blockedId)
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText = $@"
            CREATE TRIGGER block_delete BEFORE DELETE ON BatchItems
            WHEN OLD.Id = {blockedId}
            BEGIN
                SELECT RAISE(ABORT, 'delete blocked for test');
            END;";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Builds a list of items with sequential values starting at 0.
    /// </summary>
    /// <param name="count">The number of items to create.</param>
    private static List<BatchItem> CreateItems(int count) =>
        Enumerable.Range(0, count)
            .Select(i => new BatchItem { Name = $"item-{i}", Value = i })
            .ToList();
}

/// <summary>
/// Entity with an integer key used by <see cref="RepositoryBatchOperationsTests"/>.
/// </summary>
public sealed class BatchItem
{
    /// <summary>
    /// Primary key assigned by the database on insert.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Numeric value used for predicate filtering.
    /// </summary>
    public int Value { get; set; }
}

/// <summary>
/// Repository for <see cref="BatchItem"/> backed by the <c>BatchItems</c> table.
/// </summary>
public sealed class BatchItemRepository : Repository<BatchItem, int>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BatchItemRepository"/> class.
    /// </summary>
    /// <param name="database">The database connection to use.</param>
    public BatchItemRepository(DatabaseConnection database) : base(database, "BatchItems")
    {
    }
}
