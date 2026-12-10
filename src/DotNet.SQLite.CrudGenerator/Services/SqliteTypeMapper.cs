#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotNet.SQLite.CrudGenerator.Services;

/// <summary>
/// Maps CLR property types to the SQLite column type used by both generated migrations
/// and schema diffs, so that a table created from a migration compares as up to date.
/// </summary>
internal static class SqliteTypeMapper
{
    /// <summary>
    /// Returns the SQLite column type for <paramref name="clrType"/>. Nullable&lt;T&gt; is resolved to T first.
    /// <c>int</c>, <c>long</c>, <c>short</c>, <c>byte</c>, <c>bool</c> and enums map to <c>INTEGER</c>;
    /// <c>decimal</c>, <c>float</c> and <c>double</c> map to <c>REAL</c>; everything else maps to <c>TEXT</c>.
    /// Nullability of the column itself is not encoded here.
    /// </summary>
    /// <param name="clrType">The property type, possibly nullable or an enum.</param>
    /// <returns><c>INTEGER</c>, <c>REAL</c> or <c>TEXT</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clrType"/> is <see langword="null"/>.</exception>
    internal static string GetColumnType(Type clrType)
    {
        ArgumentNullException.ThrowIfNull(clrType);

        var resolved = Nullable.GetUnderlyingType(clrType) ?? clrType;

        if (resolved.IsEnum ||
            resolved == typeof(int) || resolved == typeof(long) ||
            resolved == typeof(short) || resolved == typeof(byte) ||
            resolved == typeof(bool))
            return "INTEGER";

        if (resolved == typeof(decimal) || resolved == typeof(float) || resolved == typeof(double))
            return "REAL";

        return "TEXT";
    }
}
