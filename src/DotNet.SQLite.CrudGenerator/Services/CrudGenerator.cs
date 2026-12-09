#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Diagnostics;
using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Exceptions;
using DotNet.SQLite.CrudGenerator.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DotNet.SQLite.CrudGenerator.Services;

/// <summary>
/// Drives generation across a set of entity types, logging start/end, per-table progress
/// (with elapsed time) and tables skipped by <see cref="CrudGeneratorOptions.TableFilter"/>.
/// </summary>
public sealed partial class CrudGenerator
{
    private readonly GenerationService _generationService;
    private readonly IReadOnlyList<string>? _tableFilter;
    private readonly ILogger<CrudGenerator> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CrudGenerator"/> class.
    /// </summary>
    /// <param name="options">The generation options. Validated before any work is done.</param>
    /// <param name="softDeleteOptions">Optional soft-delete configuration.</param>
    /// <param name="logger">Optional logger. Defaults to <see cref="NullLogger{T}.Instance"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
    /// <exception cref="OptionsValidationException">Thrown when <paramref name="options"/> fails validation.</exception>
    public CrudGenerator(CrudGeneratorOptions options, SoftDeleteOptions? softDeleteOptions = null, ILogger<CrudGenerator>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        _generationService = new GenerationService(options, softDeleteOptions);
        _tableFilter = options.TableFilter;
        _logger = logger ?? NullLogger<CrudGenerator>.Instance;
    }

    /// <summary>
    /// Generates repository interfaces and migration scripts for the given entity types.
    /// Entities not matched by the table filter are skipped and logged.
    /// </summary>
    /// <param name="entityTypes">The entity types to generate code for.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The paths of all files written, in generation order.</returns>
    public async Task<IReadOnlyList<string>> GenerateAsync(IEnumerable<Type> entityTypes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entityTypes);

        var entities = entityTypes.ToList();
        var written = new List<string>();
        var startedAt = Stopwatch.GetTimestamp();
        var generatedCount = 0;
        var skippedCount = 0;

        LogGenerationStarted(_logger, entities.Count);

        foreach (var entityType in entities)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsIncluded(entityType))
            {
                skippedCount++;
                LogTableSkipped(_logger, entityType.Name);
                continue;
            }

            var tableStartedAt = Stopwatch.GetTimestamp();

            written.Add(await _generationService.GenerateRepositoryInterfaceAsync(entityType, cancellationToken));
            written.Add(await _generationService.GenerateMigrationAsync(entityType, $"Create{entityType.Name}", cancellationToken));

            generatedCount++;
            LogTableGenerated(_logger, entityType.Name, generatedCount, Stopwatch.GetElapsedTime(tableStartedAt).TotalMilliseconds);
        }

        LogGenerationCompleted(_logger, generatedCount, skippedCount, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);

        return written;
    }

    private bool IsIncluded(Type entityType)
    {
        if (_tableFilter is null || _tableFilter.Count == 0)
        {
            return true;
        }

        return _tableFilter.Any(name => name.Equals(entityType.Name, StringComparison.OrdinalIgnoreCase));
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "CRUD generation started for {EntityCount} entities")]
    private static partial void LogGenerationStarted(ILogger logger, int entityCount);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Generated table {Table} ({Index} generated so far) in {ElapsedMs:F1} ms")]
    private static partial void LogTableGenerated(ILogger logger, string table, int index, double elapsedMs);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Skipped table {Table}: not in TableFilter")]
    private static partial void LogTableSkipped(ILogger logger, string table);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "CRUD generation completed: {Generated} generated, {Skipped} skipped in {ElapsedMs:F1} ms")]
    private static partial void LogGenerationCompleted(ILogger logger, int generated, int skipped, double elapsedMs);
}
