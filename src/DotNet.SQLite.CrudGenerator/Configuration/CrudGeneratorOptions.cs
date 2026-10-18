#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Text.RegularExpressions;
using DotNet.SQLite.CrudGenerator.Exceptions;

namespace DotNet.SQLite.CrudGenerator.Configuration;

/// <summary>
/// Inputs for code generation, consolidated into one object instead of loose parameters.
/// Call <see cref="Validate"/> to check them; every problem is reported in a single exception.
/// </summary>
public sealed class CrudGeneratorOptions
{
    /// <summary>
    /// The namespace used for generated repository and service code by default.
    /// </summary>
    public const string DefaultNamespace = "DotNet.SQLite.CrudGenerator.Repositories";

    // Each dot-separated segment of a namespace must be a C# identifier.
    private static readonly Regex NamespaceSegmentPattern = new(@"^[\p{L}_][\p{L}\p{Nd}_]*\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Gets or sets the directory that generated files are written to.
    /// </summary>
    public string OutputDirectory { get; set; } = "./Generated";

    /// <summary>
    /// Gets or sets the namespace used for generated code.
    /// </summary>
    public string Namespace { get; set; } = DefaultNamespace;

    /// <summary>
    /// Gets or sets the optional path to an existing SQLite database file.
    /// <see langword="null"/> means no database is involved; when set, the file must exist.
    /// </summary>
    public string? DatabasePath { get; set; }

    /// <summary>
    /// Gets or sets the optional list of model/table names to generate.
    /// <see langword="null"/> or empty means all models; every entry must be non-blank.
    /// </summary>
    public IReadOnlyList<string>? TableFilter { get; set; }

    /// <summary>
    /// Validates all options and throws <see cref="OptionsValidationException"/> listing every failure.
    /// </summary>
    /// <exception cref="OptionsValidationException">Thrown when one or more options are invalid.</exception>
    public void Validate()
    {
        var failures = new List<string>();

        if (DatabasePath is not null)
        {
            if (string.IsNullOrWhiteSpace(DatabasePath))
            {
                failures.Add("DatabasePath must not be empty or whitespace when specified.");
            }
            else if (!File.Exists(DatabasePath))
            {
                failures.Add($"DatabasePath does not exist: '{DatabasePath}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(OutputDirectory))
        {
            failures.Add("OutputDirectory must not be empty or whitespace.");
        }

        AddNamespaceFailures(failures);
        AddTableFilterFailures(failures);

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(failures);
        }
    }

    private void AddNamespaceFailures(List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(Namespace))
        {
            failures.Add("Namespace must not be empty or whitespace.");
            return;
        }

        var invalidSegments = Namespace.Split('.')
            .Where(segment => !NamespaceSegmentPattern.IsMatch(segment))
            .ToList();

        if (invalidSegments.Count > 0)
        {
            failures.Add($"Namespace '{Namespace}' is not a valid C# namespace. Invalid segment(s): '{string.Join("', '", invalidSegments)}'.");
        }
    }

    private void AddTableFilterFailures(List<string> failures)
    {
        if (TableFilter is null)
        {
            return;
        }

        for (var i = 0; i < TableFilter.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(TableFilter[i]))
            {
                failures.Add($"TableFilter[{i}] must not be empty or whitespace.");
            }
        }
    }
}
