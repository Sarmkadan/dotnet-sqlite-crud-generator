#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotNet.SQLite.CrudGenerator.Data;
using DotNet.SQLite.CrudGenerator.Exceptions;
using FluentAssertions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Data;

/// <summary>
/// Verifies that a repository round-trips non-int keys and common property types
/// (Guid key, enum, DateTime?, DateTimeOffset) through SQLite.
/// </summary>
public sealed class RepositoryRoundTripTests : IAsyncLifetime
{
    private DatabaseConnection _database = null!;
    private TypedRecordRepository _repository = null!;

    /// <summary>
    /// Opens an in-memory database and creates the table used by <see cref="TypedRecord"/>.
    /// </summary>
    public async Task InitializeAsync()
    {
        _database = new DatabaseConnection("Data Source=:memory:");
        await _database.OpenAsync();
        using var command = _database.Connection.CreateCommand();
        command.CommandText = @"
            CREATE TABLE TypedRecords (
                Id TEXT PRIMARY KEY NOT NULL,
                Name TEXT NOT NULL,
                Status INTEGER NOT NULL,
                ScheduledAt TEXT NULL,
                CreatedAt TEXT NOT NULL);";
        await command.ExecuteNonQueryAsync();
        _repository = new TypedRecordRepository(_database);
    }

    /// <summary>
    /// Disposes the in-memory database connection.
    /// </summary>
    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
    }

    /// <summary>
    /// Verifies that a record with a Guid key, enum, nullable DateTime set to a value,
    /// and DateTimeOffset comes back from the database with identical values.
    /// </summary>
    [Fact]
    public async Task GetByIdAsync_NonNullValues_RoundTripsAllTypes()
    {
        // Arrange
        var record = await InsertRawAsync(
            Guid.NewGuid(),
            TypedRecordStatus.Published,
            new DateTime(2026, 12, 10, 8, 30, 15, DateTimeKind.Utc),
            new DateTimeOffset(2026, 12, 10, 10, 30, 15, 123, TimeSpan.FromHours(2)));

        // Act
        var loaded = await _repository.GetByIdAsync(record.Id);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.Id.Should().Be(record.Id);
        loaded.Status.Should().Be(TypedRecordStatus.Published);
        loaded.ScheduledAt.Should().Be(record.ScheduledAt);
        loaded.CreatedAt.Should().Be(record.CreatedAt);
        loaded.CreatedAt.Offset.Should().Be(TimeSpan.FromHours(2));
    }

    /// <summary>
    /// Verifies that a null nullable DateTime is stored as NULL and read back as null.
    /// </summary>
    [Fact]
    public async Task GetByIdAsync_NullDateTime_ReadsBackAsNull()
    {
        // Arrange
        var record = await InsertRawAsync(
            Guid.NewGuid(),
            TypedRecordStatus.Draft,
            null,
            DateTimeOffset.UtcNow);

        // Act
        var loaded = await _repository.GetByIdAsync(record.Id);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.ScheduledAt.Should().BeNull();
        loaded.Status.Should().Be(TypedRecordStatus.Draft);
    }

    /// <summary>
    /// Verifies that updating a record with a non-null nullable DateTime and a changed enum
    /// persists both values and returns them on the next read.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_ChangedEnumAndNullableDateTime_PersistsValues()
    {
        // Arrange
        var record = await InsertRawAsync(Guid.NewGuid(), TypedRecordStatus.Draft, null, DateTimeOffset.UtcNow);
        var scheduled = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        record.Status = TypedRecordStatus.Published;
        record.ScheduledAt = scheduled;

        // Act
        var updated = await _repository.UpdateAsync(record);
        var loaded = await _repository.GetByIdAsync(record.Id);

        // Assert
        updated.Should().BeTrue();
        loaded.Should().NotBeNull();
        loaded!.Status.Should().Be(TypedRecordStatus.Published);
        loaded.ScheduledAt.Should().Be(scheduled);
    }

    /// <summary>
    /// Verifies that updating a Guid-keyed entity that does not exist throws a
    /// <see cref="RepositoryException"/> rather than an invalid cast or format exception.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_MissingGuidId_ThrowsRepositoryException()
    {
        // Arrange
        var missing = new TypedRecord
        {
            Id = Guid.NewGuid(),
            Name = "missing",
            Status = TypedRecordStatus.Draft,
            CreatedAt = DateTimeOffset.UtcNow
        };

        // Act
        var act = () => _repository.UpdateAsync(missing);

        // Assert
        var exception = await act.Should().ThrowAsync<RepositoryException>();
        exception.Which.Message.Should().Contain(missing.Id.ToString());
        exception.Which.InnerException.Should().BeNull();
    }

    /// <summary>
    /// Inserts a row with raw SQL so the test controls the storage of every column.
    /// </summary>
    private async Task<TypedRecord> InsertRawAsync(
        Guid id,
        TypedRecordStatus status,
        DateTime? scheduledAt,
        DateTimeOffset createdAt)
    {
        var record = new TypedRecord
        {
            Id = id,
            Name = "record",
            Status = status,
            ScheduledAt = scheduledAt,
            CreatedAt = createdAt
        };

        using var command = _database.Connection.CreateCommand();
        command.CommandText = @"
            INSERT INTO TypedRecords (Id, Name, Status, ScheduledAt, CreatedAt)
            VALUES (@id, @name, @status, @scheduledAt, @createdAt);";
        command.Parameters.AddWithValue("@id", record.Id);
        command.Parameters.AddWithValue("@name", record.Name);
        command.Parameters.AddWithValue("@status", (int)record.Status);
        command.Parameters.AddWithValue("@scheduledAt", scheduledAt is null ? DBNull.Value : scheduledAt.Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@createdAt", createdAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync();
        return record;
    }
}

/// <summary>
/// Entity with a Guid key, an enum, a nullable DateTime and a DateTimeOffset.
/// </summary>
public sealed class TypedRecord
{
    /// <summary>
    /// Primary key. Stored as text.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Lifecycle state, stored as its integer value.
    /// </summary>
    public TypedRecordStatus Status { get; set; }

    /// <summary>
    /// Optional scheduled time in UTC; null when not scheduled.
    /// </summary>
    public DateTime? ScheduledAt { get; set; }

    /// <summary>
    /// Creation timestamp, preserving the original offset.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Status values for <see cref="TypedRecord"/>.
/// </summary>
public enum TypedRecordStatus
{
    /// <summary>Not yet visible.</summary>
    Draft = 0,

    /// <summary>Visible to users.</summary>
    Published = 1
}

/// <summary>
/// Repository for <see cref="TypedRecord"/> keyed by <see cref="Guid"/>.
/// </summary>
public sealed class TypedRecordRepository : Repository<TypedRecord, Guid>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TypedRecordRepository"/> class.
    /// </summary>
    /// <param name="database">The database connection to use.</param>
    public TypedRecordRepository(DatabaseConnection database) : base(database, "TypedRecords")
    {
    }
}
