#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotNet.SQLite.CrudGenerator.Exceptions;

/// <summary>
/// Exception thrown when generator options fail validation. Carries every failure found, not just the first.
/// </summary>
public sealed class OptionsValidationException : DotnetSqliteCrudGeneratorException
{
    /// <summary>
    /// Gets the validation failure messages, one per broken rule.
    /// </summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="OptionsValidationException"/> class.
    /// </summary>
    /// <param name="failures">The validation failure messages. Cannot be null.</param>
    public OptionsValidationException(IReadOnlyList<string> failures)
        : base(FormatMessage(failures))
    {
        Failures = failures.ToArray();
    }

    private static string FormatMessage(IReadOnlyList<string> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);

        return $"Invalid generator options:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Select(failure => $"- {failure}"))}";
    }
}
