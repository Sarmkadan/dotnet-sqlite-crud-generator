#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Concurrent;
using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using CrudGeneratorService = DotNet.SQLite.CrudGenerator.Services.CrudGenerator;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Services;

/// <summary>
/// Contains unit tests for <see cref="CrudGeneratorService"/> and its logging behavior.
/// </summary>
public sealed class CrudGeneratorTests : IDisposable
{
    private readonly string _outputDirectory;

    public CrudGeneratorTests()
    {
        _outputDirectory = Path.Combine(Path.GetTempPath(), "CrudGeneratorTests", Guid.NewGuid().ToString());
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, true);
        }
    }

    [Fact]
    public async Task GenerateAsync_TwoEntities_LogsStartPerTableProgressAndCompletion()
    {
        // Arrange
        var logger = new CapturingLogger<CrudGeneratorService>();
        var generator = new CrudGeneratorService(CreateOptions(), logger: logger);

        // Act
        var written = await generator.GenerateAsync(new[] { typeof(User), typeof(Product) });

        // Assert
        written.Should().NotBeEmpty();
        logger.Entries.Should().Contain(e => e.EventId.Id == 1 && e.Message == "CRUD generation started for 2 entities");
        logger.Entries.Count(e => e.EventId.Id == 2).Should().Be(2);
        logger.Entries.Should().Contain(e => e.EventId.Id == 2 && e.Message.StartsWith("Generated table User (1 generated so far) in ", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.EventId.Id == 2 && e.Message.StartsWith("Generated table Product (2 generated so far) in ", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.EventId.Id == 4 && e.Message.StartsWith("CRUD generation completed: 2 generated, 0 skipped in ", StringComparison.Ordinal));
        logger.Entries.Select(e => e.EventId.Id).Should().Equal(1, 2, 2, 4);
    }

    [Fact]
    public async Task GenerateAsync_TableElapsedTime_IsLoggedAsNonNegativeMilliseconds()
    {
        // Arrange
        var logger = new CapturingLogger<CrudGeneratorService>();
        var generator = new CrudGeneratorService(CreateOptions(), logger: logger);

        // Act
        await generator.GenerateAsync(new[] { typeof(User) });

        // Assert
        var tableEntry = logger.Entries.Single(e => e.EventId.Id == 2);
        var elapsedText = tableEntry.Message.Split(" in ", StringSplitOptions.None)[1];
        double.Parse(elapsedText.Replace(" ms", string.Empty), System.Globalization.CultureInfo.InvariantCulture)
            .Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task GenerateAsync_TableNotInFilter_IsSkippedAndLogged()
    {
        // Arrange
        var logger = new CapturingLogger<CrudGeneratorService>();
        var options = CreateOptions();
        options.TableFilter = new[] { "user" };
        var generator = new CrudGeneratorService(options, logger: logger);

        // Act
        var written = await generator.GenerateAsync(new[] { typeof(User), typeof(Product) });

        // Assert
        logger.Entries.Should().Contain(e => e.EventId.Id == 3 && e.Message == "Skipped table Product: not in TableFilter");
        logger.Entries.Should().Contain(e => e.EventId.Id == 2 && e.Message.StartsWith("Generated table User ", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.EventId.Id == 4 && e.Message.StartsWith("CRUD generation completed: 1 generated, 1 skipped in ", StringComparison.Ordinal));
        written.Should().OnlyContain(path => Path.GetFileName(path).Contains("User", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GenerateAsync_NoLoggerProvided_GeneratesWithoutThrowing()
    {
        // Arrange
        var generator = new CrudGeneratorService(CreateOptions());

        // Act
        var written = await generator.GenerateAsync(new[] { typeof(User) });

        // Assert
        written.Should().NotBeEmpty();
        written.Should().OnlyContain(path => File.Exists(path));
    }

    [Fact]
    public async Task GenerateAsync_EmptyEntityList_LogsStartAndCompletionWithZeroCounts()
    {
        // Arrange
        var logger = new CapturingLogger<CrudGeneratorService>();
        var generator = new CrudGeneratorService(CreateOptions(), logger: logger);

        // Act
        var written = await generator.GenerateAsync(Array.Empty<Type>());

        // Assert
        written.Should().BeEmpty();
        logger.Entries.Select(e => e.EventId.Id).Should().Equal(1, 4);
        logger.Entries[0].Message.Should().Be("CRUD generation started for 0 entities");
        logger.Entries[1].Message.Should().StartWith("CRUD generation completed: 0 generated, 0 skipped in ");
    }

    private CrudGeneratorOptions CreateOptions() => new() { OutputDirectory = _outputDirectory };

    /// <summary>
    /// Logger that records every entry so tests can assert on event IDs, levels and formatted messages.
    /// </summary>
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();

        public IReadOnlyList<LogEntry> Entries => _entries.ToArray();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _entries.Enqueue(new LogEntry(logLevel, eventId, formatter(state, exception)));
        }
    }

    private sealed record LogEntry(LogLevel Level, EventId EventId, string Message);
}
