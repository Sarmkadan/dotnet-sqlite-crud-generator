#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DotNet.SQLite.CrudGenerator.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Services;

/// <summary>
/// Contains unit tests for <see cref="CodeWriter"/>.
/// </summary>
public sealed class CodeWriterTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly string _testFilePath;

    public CodeWriterTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), "CodeWriterTests", Guid.NewGuid().ToString());
        _testFilePath = Path.Combine(_testDirectory, "test.txt");
        Directory.CreateDirectory(_testDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }

    [Fact]
    public async Task WriteAsync_WritesFileAndLogsInformation()
    {
        // Arrange
        var logger = Substitute.For<ILogger<CodeWriter>>();
        var writer = new CodeWriter(logger);
        var content = "Hello, World!";

        // Act
        await writer.WriteAsync(_testFilePath, content);

        // Assert
        File.Exists(_testFilePath).Should().BeTrue();
        var savedContent = await File.ReadAllTextAsync(_testFilePath);
        savedContent.Should().Be(content);

        // Verify that Information log was logged for file written
        logger.Received(1).Log(
            LogLevel.Information,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception, string>>());
    }

    [Fact]
    public async Task WriteAsync_SkipsUnchangedFileAndLogsDebug()
    {
        // Arrange
        var logger = Substitute.For<ILogger<CodeWriter>>();
        var writer = new CodeWriter(logger);
        var content = "Hello, World!";
        File.WriteAllText(_testFilePath, content);

        // Act
        await writer.WriteAsync(_testFilePath, content);

        // Assert
        // Verify that Debug log was logged for file skipped as unchanged
        logger.Received(1).Log(
            LogLevel.Debug,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception, string>>());
    }

    [Fact]
    public async Task WriteAsync_LogsErrorAndRethrowsOnIoFailure()
    {
        // Arrange
        var logger = Substitute.For<ILogger<CodeWriter>>();
        var writer = new CodeWriter(logger);
        // Create the file with initial content
        File.WriteAllText(_testFilePath, "initial");
        // Open the file with exclusive write lock to cause an IO exception on write
        var stream = File.Open(_testFilePath, FileMode.Open, FileAccess.Write, FileShare.None);
        try
        {
            // Act
            Func<Task> act = async () => await writer.WriteAsync(_testFilePath, "new content");

            // Assert
            await act.Should().ThrowAsync<IOException>();
            // Verify that Error log was logged
            logger.Received(1).Log(
                LogLevel.Error,
                Arg.Any<EventId>(),
                Arg.Any<object>(),
                Arg.Any<Exception>(),
                Arg.Any<Func<object, Exception, string>>());
        }
        finally
        {
            stream.Dispose();
        }
    }

    [Fact]
    public void Write_WritesFileAndLogsInformation()
    {
        // Arrange
        var logger = Substitute.For<ILogger<CodeWriter>>();
        var writer = new CodeWriter(logger);
        var content = "Hello, World!";

        // Act
        writer.Write(_testFilePath, content);

        // Assert
        File.Exists(_testFilePath).Should().BeTrue();
        var savedContent = File.ReadAllText(_testFilePath);
        savedContent.Should().Be(content);

        // Verify that Information log was logged for file written
        logger.Received(1).Log(
            LogLevel.Information,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception, string>>());
    }

    [Fact]
    public void Write_SkipsUnchangedFileAndLogsDebug()
    {
        // Arrange
        var logger = Substitute.For<ILogger<CodeWriter>>();
        var writer = new CodeWriter(logger);
        var content = "Hello, World!";
        File.WriteAllText(_testFilePath, content);

        // Act
        writer.Write(_testFilePath, content);

        // Assert
        // Verify that Debug log was logged for file skipped as unchanged
        logger.Received(1).Log(
            LogLevel.Debug,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception, string>>());
    }

    [Fact]
    public void Write_LogsErrorAndRethrowsOnIoFailure()
    {
        // Arrange
        var logger = Substitute.For<ILogger<CodeWriter>>();
        var writer = new CodeWriter(logger);
        // Create the file with initial content
        File.WriteAllText(_testFilePath, "initial");
        // Open the file with exclusive write lock to cause an IO exception on write
        var stream = File.Open(_testFilePath, FileMode.Open, FileAccess.Write, FileShare.None);
        try
        {
            // Act
            Action act = () => writer.Write(_testFilePath, "new content");

            // Assert
            act.Should().Throw<IOException>();
            // Verify that Error log was logged
            logger.Received(1).Log(
                LogLevel.Error,
                Arg.Any<EventId>(),
                Arg.Any<object>(),
                Arg.Any<Exception>(),
                Arg.Any<Func<object, Exception, string>>());
        }
        finally
        {
            stream.Dispose();
        }
    }
}