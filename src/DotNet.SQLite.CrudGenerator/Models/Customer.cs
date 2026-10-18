#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.ComponentModel.DataAnnotations;

namespace DotNet.SQLite.CrudGenerator.Models;

/// <summary>
/// Represents a customer entity.
/// </summary>
public sealed class Customer
{
    public int Id { get; set; }
    [Required]
    public string Name { get; set; } = default!;
    public decimal? Balance { get; set; }
}