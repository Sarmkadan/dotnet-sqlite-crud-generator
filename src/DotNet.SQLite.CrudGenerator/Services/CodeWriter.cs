#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.IO;
using Microsoft.Extensions.Logging;

namespace DotNet.SQLite.CrudGenerator.Services;

/// <summary>
/// Service for writing files with structured logging.
/// Provides methods to write files with information, debug, and error logging.
/// </summary>
public sealed class CodeWriter
{
    private readonly ILogger<CodeWriter>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CodeWriter"/> class.
    /// </summary>
    /// <param name="logger">Optional logger for structured logging.</param>
    public CodeWriter(ILogger<CodeWriter>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Writes content to a file with logging.
    /// Logs information when file is written, debug when skipped as unchanged, and error on IO failure.
    /// </summary>
    /// <param name="filePath">The path of the file to write.</param>
    /// <param name="content">The content to write to the file.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <exception cref="IOException">Thrown when an IO failure occurs.</exception>
    public async Task WriteAsync(string filePath, string content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            // Check if file exists and content is the same
            if (File.Exists(filePath))
            {
                var existingContent = await File.ReadAllTextAsync(filePath, cancellationToken);
                if (existingContent == content)
                {
                    // Log debug when file is skipped as unchanged
                    using (_logger?.BeginScope(new Dictionary<string, object> { ["FilePath"] = filePath }))
                    {
                        _logger?.LogDebug("File skipped as unchanged: {FilePath}", filePath);
                    }
                    return;
                }
            }

            // Write the file
            await File.WriteAllTextAsync(filePath, content, cancellationToken);

            // Log information when file is written
            var byteCount = System.Text.Encoding.UTF8.GetByteCount(content);
            using (_logger?.BeginScope(new Dictionary<string, object> { ["FilePath"] = filePath, ["ByteCount"] = byteCount }))
            {
                _logger?.LogInformation("File written: {FilePath} ({ByteCount} bytes)", filePath, byteCount);
            }
        }
        catch (Exception ex)
        {
            // Log error with exception on IO failure
            using (_logger?.BeginScope(new Dictionary<string, object> { ["FilePath"] = filePath }))
            {
                _logger?.LogError(ex, "Failed to write file: {FilePath}", filePath);
            }
            throw; // Rethrow the exception
        }
    }

    /// <summary>
    /// Writes content to a file synchronously with logging.
    /// Logs information when file is written, debug when skipped as unchanged, and error on IO failure.
    /// </summary>
    /// <param name="filePath">The path of the file to write.</param>
    /// <param name="content">The content to write to the file.</param>
    /// <exception cref="IOException">Thrown when an IO failure occurs.</exception>
    public void Write(string filePath, string content)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            // Check if file exists and content is the same
            if (File.Exists(filePath))
            {
                var existingContent = File.ReadAllText(filePath);
                if (existingContent == content)
                {
                    // Log debug when file is skipped as unchanged
                    using (_logger?.BeginScope(new Dictionary<string, object> { ["FilePath"] = filePath }))
                    {
                        _logger?.LogDebug("File skipped as unchanged: {FilePath}", filePath);
                    }
                    return;
                }
            }

            // Write the file
            File.WriteAllText(filePath, content);

            // Log information when file is written
            var byteCount = System.Text.Encoding.UTF8.GetByteCount(content);
            using (_logger?.BeginScope(new Dictionary<string, object> { ["FilePath"] = filePath, ["ByteCount"] = byteCount }))
            {
                _logger?.LogInformation("File written: {FilePath} ({ByteCount} bytes)", filePath, byteCount);
            }
        }
        catch (Exception ex)
        {
            // Log error with exception on IO failure
            using (_logger?.BeginScope(new Dictionary<string, object> { ["FilePath"] = filePath }))
            {
                _logger?.LogError(ex, "Failed to write file: {FilePath}", filePath);
            }
            throw; // Rethrow the exception
        }
    }
}