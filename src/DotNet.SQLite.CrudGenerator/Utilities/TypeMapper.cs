#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Frozen;
using DotNet.SQLite.CrudGenerator.Configuration;

namespace DotNet.SQLite.CrudGenerator.Utilities;

/// <summary>
/// Maps SQLite declared column types to C# type names. Built-in mappings cover the core SQLite
/// affinities; <see cref="TypeMapperOptions.CustomMappings"/> overrides them and
/// <see cref="TypeMapperOptions.FallbackType"/> is used for anything else.
/// </summary>
public sealed class TypeMapper
{
    // Core SQLite affinities. Overridden per key by TypeMapperOptions.CustomMappings.
    private static readonly FrozenDictionary<string, string> _builtInMappings =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["INTEGER"] = "long",
            ["REAL"] = "double",
            ["TEXT"] = "string",
            ["BLOB"] = "byte[]",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly FrozenDictionary<string, string> _mappings;

    /// <summary>
    /// Gets the C# type name returned for declared types with no mapping.
    /// </summary>
    public string FallbackType { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="TypeMapper"/> class after validating <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The mapping configuration. Cannot be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
    /// <exception cref="Exceptions.OptionsValidationException">Thrown when <paramref name="options"/> is invalid. Lists every failure.</exception>
    public TypeMapper(TypeMapperOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var merged = new Dictionary<string, string>(_builtInMappings, StringComparer.OrdinalIgnoreCase);
        foreach (var (sqliteType, csharpType) in options.CustomMappings)
        {
            merged[sqliteType] = csharpType;
        }

        _mappings = merged.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        FallbackType = options.FallbackType!;
    }

    /// <summary>
    /// Returns the C# type name for a SQLite declared column type. Size arguments are ignored,
    /// so <c>VARCHAR(255)</c> is looked up as <c>VARCHAR</c>.
    /// </summary>
    /// <param name="declaredType">The declared column type, e.g. <c>INTEGER</c> or <c>VARCHAR(255)</c>. Cannot be null or whitespace.</param>
    /// <returns>The mapped C# type name, or <see cref="FallbackType"/> when no mapping exists.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="declaredType"/> is null or whitespace.</exception>
    public string Map(string declaredType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(declaredType);

        var sqliteType = declaredType.Split('(')[0].Trim();

        return _mappings.TryGetValue(sqliteType, out var csharpType) ? csharpType : FallbackType;
    }
}
