#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Exceptions;
using DotNet.SQLite.CrudGenerator.Utilities;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Utilities;

/// <summary>
/// Unit tests for <see cref="TypeMapper"/> construction and SQLite-to-C# type lookup.
/// </summary>
public sealed class TypeMapperTests
{
    /// <summary>
    /// Validates that a mapper built without overrides maps the core SQLite affinities to their built-in C# types.
    /// </summary>
    [Theory]
    [InlineData("INTEGER", "long")]
    [InlineData("REAL", "double")]
    [InlineData("TEXT", "string")]
    [InlineData("BLOB", "byte[]")]
    public void Map_BuiltInAffinity_ReturnsBuiltInCSharpType(string declaredType, string expected)
    {
        // Arrange
        var mapper = new TypeMapper(new TypeMapperOptions { FallbackType = "object" });

        // Act
        var result = mapper.Map(declaredType);

        // Assert
        result.Should().Be(expected);
    }

    /// <summary>
    /// Validates that declared type lookup ignores case and size arguments.
    /// </summary>
    [Theory]
    [InlineData("integer", "long")]
    [InlineData("Text", "string")]
    [InlineData("VARCHAR(255)", "object")]
    [InlineData("TEXT(10)", "string")]
    [InlineData("  real  ", "double")]
    public void Map_DeclaredTypeVariants_NormalizesBeforeLookup(string declaredType, string expected)
    {
        // Arrange
        var mapper = new TypeMapper(new TypeMapperOptions { FallbackType = "object" });

        // Act
        var result = mapper.Map(declaredType);

        // Assert
        result.Should().Be(expected);
    }

    /// <summary>
    /// Validates that custom mappings override built-in mappings and add new ones.
    /// </summary>
    [Fact]
    public void Map_CustomMappings_OverrideBuiltInAndAddNew()
    {
        // Arrange
        var mapper = new TypeMapper(new TypeMapperOptions
        {
            FallbackType = "object",
            CustomMappings = new Dictionary<string, string>
            {
                ["text"] = "Guid",
                ["DATETIME"] = "DateTime",
            },
        });

        // Act
        var overridden = mapper.Map("TEXT");
        var added = mapper.Map("datetime");

        // Assert
        overridden.Should().Be("Guid");
        added.Should().Be("DateTime");
    }

    /// <summary>
    /// Validates that declared types with no mapping resolve to the configured fallback type.
    /// </summary>
    [Fact]
    public void Map_UnknownDeclaredType_ReturnsFallbackType()
    {
        // Arrange
        var mapper = new TypeMapper(new TypeMapperOptions { FallbackType = "string" });

        // Act
        var result = mapper.Map("UNKNOWN_TYPE");

        // Assert
        result.Should().Be("string");
        mapper.FallbackType.Should().Be("string");
    }

    /// <summary>
    /// Validates that a null options instance is rejected.
    /// </summary>
    [Fact]
    public void Constructor_NullOptions_ThrowsArgumentNullException()
    {
        // Arrange
        TypeMapperOptions? options = null;

        // Act
        var act = () => new TypeMapper(options!);

        // Assert
        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    /// Validates that construction fails fast with every invalid entry when the options are invalid.
    /// </summary>
    [Fact]
    public void Constructor_InvalidOptions_ThrowsOptionsValidationExceptionListingEveryFailure()
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            CustomMappings = new Dictionary<string, string>
            {
                ["DATETIME"] = "not valid",
                ["GUID"] = "",
            },
        };

        // Act
        var act = () => new TypeMapper(options);

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().BeEquivalentTo(new[]
            {
                "CustomMappings['DATETIME'] = 'not valid' is not a valid C# type name.",
                "CustomMappings['GUID'] has an empty C# type name.",
                "FallbackType must be configured with a non-empty C# type name for unknown declared types.",
            });
    }

    /// <summary>
    /// Validates that changing the options after construction does not affect an existing mapper.
    /// </summary>
    [Fact]
    public void Map_OptionsMutatedAfterConstruction_KeepsValidatedSnapshot()
    {
        // Arrange
        var options = new TypeMapperOptions
        {
            FallbackType = "string",
            CustomMappings = new Dictionary<string, string> { ["DATETIME"] = "DateTime" },
        };
        var mapper = new TypeMapper(options);

        // Act
        options.CustomMappings["DATETIME"] = "int x";
        options.FallbackType = null;
        var result = mapper.Map("DATETIME");

        // Assert
        result.Should().Be("DateTime");
        mapper.FallbackType.Should().Be("string");
    }
}
