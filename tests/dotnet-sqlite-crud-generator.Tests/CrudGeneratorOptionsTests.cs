#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Exceptions;
using DotNet.SQLite.CrudGenerator.Services;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests;

/// <summary>
/// Unit tests for <see cref="CrudGeneratorOptions"/> validation.
/// </summary>
public sealed class CrudGeneratorOptionsTests
{
    /// <summary>
    /// Validates that default options pass validation without a database path or table filter.
    /// </summary>
    [Fact]
    public void Validate_DefaultOptions_DoesNotThrow()
    {
        // Arrange
        var options = new CrudGeneratorOptions();

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().NotThrow();
    }

    /// <summary>
    /// Validates the happy path with every option set to a valid value.
    /// </summary>
    [Fact]
    public void Validate_AllOptionsValid_DoesNotThrow()
    {
        // Arrange
        var databasePath = CreateTempDatabaseFile();
        try
        {
            var options = new CrudGeneratorOptions
            {
                OutputDirectory = "./Out",
                Namespace = "My_App.Data2.Models",
                DatabasePath = databasePath,
                TableFilter = new[] { "User", "Order" }
            };

            // Act
            var act = () => options.Validate();

            // Assert
            act.Should().NotThrow();
        }
        finally
        {
            File.Delete(databasePath);
        }
    }

    /// <summary>
    /// Validates that a blank output directory is rejected.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Validate_BlankOutputDirectory_ThrowsWithOutputDirectoryFailure(string? outputDirectory)
    {
        // Arrange
        var options = new CrudGeneratorOptions { OutputDirectory = outputDirectory! };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Contain("OutputDirectory");
    }

    /// <summary>
    /// Validates that a blank namespace is rejected.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_BlankNamespace_ThrowsWithNamespaceFailure(string ns)
    {
        // Arrange
        var options = new CrudGeneratorOptions { Namespace = ns };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Contain("Namespace must not be empty");
    }

    /// <summary>
    /// Validates that namespaces containing a segment that is not a C# identifier are rejected.
    /// </summary>
    [Theory]
    [InlineData("My-App.Models")]
    [InlineData("1App.Models")]
    [InlineData("App..Models")]
    [InlineData("App.Models.")]
    [InlineData("My App")]
    [InlineData("App.Models\n")]
    public void Validate_InvalidNamespaceSegment_ThrowsWithNamespaceFailure(string ns)
    {
        // Arrange
        var options = new CrudGeneratorOptions { Namespace = ns };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Contain("is not a valid C# namespace");
    }

    /// <summary>
    /// Validates that a namespace made of valid identifier segments, including underscores and digits after the first character, is accepted.
    /// </summary>
    [Theory]
    [InlineData("App")]
    [InlineData("_App.Models2")]
    [InlineData("Ünïcode.Ñame")]
    public void Validate_ValidNamespaceSegments_DoesNotThrow(string ns)
    {
        // Arrange
        var options = new CrudGeneratorOptions { Namespace = ns };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().NotThrow();
    }

    /// <summary>
    /// Validates that a database path set to a blank value is rejected.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankDatabasePath_ThrowsWithDatabasePathFailure(string databasePath)
    {
        // Arrange
        var options = new CrudGeneratorOptions { DatabasePath = databasePath };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Contain("DatabasePath must not be empty");
    }

    /// <summary>
    /// Validates that a database path pointing to a missing file is rejected.
    /// </summary>
    [Fact]
    public void Validate_DatabasePathMissingFile_ThrowsWithDatabasePathFailure()
    {
        // Arrange
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.db");
        var options = new CrudGeneratorOptions { DatabasePath = missingPath };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Contain(missingPath);
    }

    /// <summary>
    /// Validates that a table filter containing a blank entry is rejected.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_BlankTableFilterEntry_ThrowsWithTableFilterFailure(string entry)
    {
        // Arrange
        var options = new CrudGeneratorOptions { TableFilter = new[] { "User", entry } };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Be("TableFilter[1] must not be empty or whitespace.");
    }

    /// <summary>
    /// Validates that an empty table filter means all models and is accepted.
    /// </summary>
    [Fact]
    public void Validate_EmptyTableFilter_DoesNotThrow()
    {
        // Arrange
        var options = new CrudGeneratorOptions { TableFilter = Array.Empty<string>() };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().NotThrow();
    }

    /// <summary>
    /// Validates that every broken rule is reported in a single exception rather than stopping at the first.
    /// </summary>
    [Fact]
    public void Validate_MultipleProblems_ReportsAllFailuresInOneException()
    {
        // Arrange
        var options = new CrudGeneratorOptions
        {
            OutputDirectory = " ",
            Namespace = "Bad-Name",
            DatabasePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.db"),
            TableFilter = new[] { "" }
        };

        // Act
        var act = () => options.Validate();

        // Assert
        var exception = act.Should().Throw<OptionsValidationException>().Which;
        exception.Failures.Should().HaveCount(4);
        exception.Message.Should().Contain("OutputDirectory")
            .And.Contain("Bad-Name")
            .And.Contain("DatabasePath does not exist")
            .And.Contain("TableFilter[0]");
    }

    /// <summary>
    /// Validates that <see cref="GenerationService"/> rejects invalid options at construction, before any output is created.
    /// </summary>
    [Fact]
    public void GenerationService_InvalidOptions_ThrowsAtConstruction()
    {
        // Arrange
        var options = new CrudGeneratorOptions { Namespace = "1Invalid" };

        // Act
        var act = () => new GenerationService(options);

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle();
    }

    private static string CreateTempDatabaseFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }
}
