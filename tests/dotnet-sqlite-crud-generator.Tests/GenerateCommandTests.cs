#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DotNet.SQLite.CrudGenerator.CLI;
using FluentAssertions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests;

/// <summary>
/// Tests for the <see cref="GenerateCommand"/> class, verifying that generated files
/// contain the generator output rather than the file paths returned by the generation service.
/// </summary>
public sealed class GenerateCommandTests : IDisposable
{
    private readonly string _outputDirectory;

    public GenerateCommandTests()
    {
        _outputDirectory = Path.Combine(Path.GetTempPath(), $"crud-generate-{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputDirectory))
            Directory.Delete(_outputDirectory, recursive: true);
    }

    [Fact]
    public async Task ExecuteAsync_WithSampleModel_WritesFilesWithRealContent()
    {
        // Arrange
        var command = new GenerateCommand();
        var args = new[] { "--model", "User", "--output", _outputDirectory };

        // Act
        var result = await command.ExecuteAsync(args);

        // Assert
        result.Should().Be(0);

        var files = Directory.GetFiles(_outputDirectory);
        files.Should().HaveCount(4);
        files.Select(Path.GetFileName).Should().Contain(new[]
        {
            "IUserRepository.cs",
            "UserRepository.cs",
            "User.proto"
        });
        files.Should().ContainSingle(f => f.EndsWith("_CreateUser.sql", StringComparison.Ordinal));
        files.Should().NotContain(f => f.EndsWith("Service.cs", StringComparison.Ordinal));

        foreach (var file in files)
        {
            var content = await File.ReadAllTextAsync(file);
            content.Should().NotContain(_outputDirectory, "file content must not be a path returned by the generator");

            switch (Path.GetExtension(file))
            {
                case ".cs":
                    content.Should().Contain("namespace ");
                    content.Should().Contain("public ");
                    break;
                case ".proto":
                    content.Should().Contain("syntax = \"proto3\";");
                    break;
                case ".sql":
                    content.Should().Contain("CREATE TABLE IF NOT EXISTS Users (");
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected generated file: {file}");
            }
        }
    }

    [Fact]
    public async Task ExecuteAsync_WithSampleModel_ImplementationFileIsGeneratedOnce()
    {
        // Arrange
        var command = new GenerateCommand();
        var args = new[] { "-m", "User", "-o", _outputDirectory, "--no-grpc" };

        // Act
        var result = await command.ExecuteAsync(args);

        // Assert
        result.Should().Be(0);

        var implementation = await File.ReadAllTextAsync(Path.Combine(_outputDirectory, "UserRepository.cs"));
        implementation.Should().Contain("public sealed class UserRepository");
        implementation.Should().Contain("IUserRepository");
        Directory.GetFiles(_outputDirectory, "*.proto").Should().BeEmpty();
    }
}
