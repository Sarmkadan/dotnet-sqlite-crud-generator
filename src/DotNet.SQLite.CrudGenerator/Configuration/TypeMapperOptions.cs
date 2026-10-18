#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotNet.SQLite.CrudGenerator.Exceptions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNet.SQLite.CrudGenerator.Configuration;

/// <summary>
/// Configuration for mapping SQLite declared column types to C# type names.
/// </summary>
public sealed class TypeMapperOptions
{
    /// <summary>
    /// Gets or sets the overrides applied on top of the built-in SQLite-to-C# mappings.
    /// Keys are SQLite type names (compared case-insensitively); values are C# type names.
    /// </summary>
    public IDictionary<string, string> CustomMappings { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets the C# type name used for declared types that have no mapping. Must be set.
    /// </summary>
    public string? FallbackType { get; set; }

    /// <summary>
    /// Validates all mapping options and throws <see cref="OptionsValidationException"/> listing every failure.
    /// </summary>
    /// <exception cref="OptionsValidationException">Thrown when one or more mapping options are invalid.</exception>
    public void Validate()
    {
        var failures = new List<string>();

        AddCustomMappingFailures(failures);
        AddFallbackTypeFailures(failures);

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(failures);
        }
    }

    private void AddCustomMappingFailures(List<string> failures)
    {
        if (CustomMappings is null)
        {
            failures.Add("CustomMappings must not be null.");
            return;
        }

        foreach (var (key, csharpType) in CustomMappings)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                failures.Add($"CustomMappings contains an empty SQLite type name (mapped to '{csharpType}').");
            }
            else if (key != key.Trim())
            {
                failures.Add($"CustomMappings key '{key}' must not have leading or trailing whitespace.");
            }
            else if (key.Contains('('))
            {
                failures.Add($"CustomMappings key '{key}' must be a bare SQLite type name without size arguments (e.g. 'TEXT', not 'VARCHAR(255)').");
            }

            if (string.IsNullOrWhiteSpace(csharpType))
            {
                failures.Add($"CustomMappings['{key}'] has an empty C# type name.");
            }
            else if (!IsValidCSharpTypeName(csharpType))
            {
                failures.Add($"CustomMappings['{key}'] = '{csharpType}' is not a valid C# type name.");
            }
        }

        var duplicateKeys = CustomMappings.Keys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .GroupBy(key => key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => $"'{string.Join("', '", group)}'");

        foreach (var duplicateGroup in duplicateKeys)
        {
            failures.Add($"CustomMappings contains duplicate SQLite type names (case-insensitive): {duplicateGroup}.");
        }
    }

    private void AddFallbackTypeFailures(List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(FallbackType))
        {
            failures.Add("FallbackType must be configured with a non-empty C# type name for unknown declared types.");
        }
        else if (!IsValidCSharpTypeName(FallbackType))
        {
            failures.Add($"FallbackType = '{FallbackType}' is not a valid C# type name.");
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="typeName"/> parses as a single C# type with no diagnostics
    /// and no surrounding whitespace.
    /// </summary>
    internal static bool IsValidCSharpTypeName(string typeName)
    {
        TypeSyntax typeSyntax = SyntaxFactory.ParseTypeName(typeName);

        return !typeSyntax.ContainsDiagnostics && typeSyntax.ToString() == typeName;
    }
}
