#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Exceptions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Configuration;

/// <summary>
/// Unit tests for <see cref="TypeMapperOptions"/> validation.
/// </summary>
public sealed class TypeMapperOptionsTests
{
    /// <summary>
    /// Validates that a valid fallback type with no custom mappings passes validation.
    /// </summary>
    [Fact]
    public void Validate_FallbackOnlyNoCustomMappings_DoesNotThrow()
    {
        // Arrange
        var options = new TypeMapperOptions { FallbackType = "string" };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().NotThrow();
    }

    /// <summary>
    /// Validates that valid custom mappings with generic and nullable C# types pass validation.
    /// </summary>
    [Fact]
    public void Validate_ValidCustomMappings_DoesNotThrow()
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "object",
            CustomMappings = new Dictionary<string, string>
            {
                ["DATETIME"] = "DateTime",
                ["BOOLEAN"] = "bool?",
                ["JSON"] = "System.Text.Json.Nodes.JsonNode",
                ["TAGS"] = "List<string>",
                ["PAIRS"] = "Dictionary<string, int[]>",
            },
        };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().NotThrow();
    }

    /// <summary>
    /// Validates that a missing fallback type is reported.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_FallbackTypeNotConfigured_ThrowsWithFallbackFailure(string? fallbackType)
    {
        // Arrange
        var options = new TypeMapperOptions { FallbackType = fallbackType };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Contain("FallbackType must be configured");
    }

    /// <summary>
    /// Validates that a fallback type that is not a valid C# type name is reported.
    /// </summary>
    [Theory]
    [InlineData("class")]
    [InlineData("int x")]
    [InlineData("List<int")]
    [InlineData("1Foo")]
    [InlineData(" string")]
    public void Validate_FallbackTypeInvalidCSharp_ThrowsWithFallbackFailure(string fallbackType)
    {
        // Arrange
        var options = new TypeMapperOptions { FallbackType = fallbackType };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Be($"FallbackType = '{fallbackType}' is not a valid C# type name.");
    }

    /// <summary>
    /// Validates that a null custom mappings dictionary is reported.
    /// </summary>
    [Fact]
    public void Validate_CustomMappingsNull_ThrowsWithNullFailure()
    {
        // Arrange
        var options = new TypeMapperOptions { FallbackType = "string", CustomMappings = null! };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Be("CustomMappings must not be null.");
    }

    /// <summary>
    /// Validates that empty or whitespace SQLite keys are reported.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_EmptySqliteKey_ThrowsWithEmptyKeyFailure(string key)
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "string",
            CustomMappings = new Dictionary<string, string> { [key] = "int" },
        };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Be("CustomMappings contains an empty SQLite type name (mapped to 'int').");
    }

    /// <summary>
    /// Validates that SQLite keys with surrounding whitespace or size arguments are reported.
    /// </summary>
    [Theory]
    [InlineData(" TEXT ", "CustomMappings key ' TEXT ' must not have leading or trailing whitespace.")]
    [InlineData("VARCHAR(255)", "CustomMappings key 'VARCHAR(255)' must be a bare SQLite type name without size arguments (e.g. 'TEXT', not 'VARCHAR(255)').")]
    public void Validate_SqliteKeyNotBare_ThrowsWithKeyFailure(string key, string expectedFailure)
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "string",
            CustomMappings = new Dictionary<string, string> { [key] = "string" },
        };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Be(expectedFailure);
    }

    /// <summary>
    /// Validates that SQLite keys differing only by case are reported as duplicates,
    /// even when the dictionary itself uses the default (case-sensitive) comparer.
    /// </summary>
    [Fact]
    public void Validate_DuplicateKeysDifferingByCase_ThrowsWithDuplicateFailure()
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "string",
            CustomMappings = new Dictionary<string, string>
            {
                ["text"] = "string",
                ["TEXT"] = "char[]",
            },
        };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle()
            .Which.Should().Be("CustomMappings contains duplicate SQLite type names (case-insensitive): 'text', 'TEXT'.");
    }

    /// <summary>
    /// Validates that empty and syntactically invalid C# type names are reported for each entry.
    /// </summary>
    [Fact]
    public void Validate_InvalidCSharpTypeNames_ThrowsWithEveryInvalidEntry()
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "string",
            CustomMappings = new Dictionary<string, string>
            {
                ["INTEGER"] = "",
                ["REAL"] = "class",
                ["TEXT"] = "int x",
                ["BLOB"] = "List<byte",
                ["DATETIME"] = "DateTime",
            },
        };

        // Act
        var act = () => options.Validate();

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().BeEquivalentTo(new[]
            {
                "CustomMappings['INTEGER'] has an empty C# type name.",
                "CustomMappings['REAL'] = 'class' is not a valid C# type name.",
                "CustomMappings['TEXT'] = 'int x' is not a valid C# type name.",
                "CustomMappings['BLOB'] = 'List<byte' is not a valid C# type name.",
            });
    }

    /// <summary>
    /// Validates that every failure across custom mappings and the fallback type is reported in a single exception.
    /// </summary>
    [Fact]
    public void Validate_MultipleProblems_ThrowsListingEveryFailure()
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "not a type",
            CustomMappings = new Dictionary<string, string>
            {
                [""] = "int",
                ["text"] = "string",
                ["TEXT"] = "1bad",
            },
        };

        // Act
        var act = () => options.Validate();

        // Assert
        var exception = act.Should().Throw<OptionsValidationException>().Which;
        exception.Failures.Should().HaveCount(4);
        exception.Message.Should().Contain("CustomMappings contains an empty SQLite type name")
            .And.Contain("CustomMappings['TEXT'] = '1bad' is not a valid C# type name.")
            .And.Contain("CustomMappings contains duplicate SQLite type names (case-insensitive): 'text', 'TEXT'.")
            .And.Contain("FallbackType = 'not a type' is not a valid C# type name.");
    }
}
