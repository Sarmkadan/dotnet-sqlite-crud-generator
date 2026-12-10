#nullable enable

using System.Globalization;
using DotNet.SQLite.CrudGenerator.Formatters;
using FluentAssertions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Formatters;

public class CsvFormatterTests
{
    [Fact]
    public void Parse_Collection_ReturnsCorrectObjects()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\n1,John Doe,john@example.com\n2,Jane Smith,jane@example.com";

        // Act
        var result = formatter.ParseCollection<Person>(csv)?.ToList();

        // Assert
        result.Should().NotBeNull();
        result.Should().HaveCount(2);
        result![0].Id.Should().Be(1);
        result[0].Name.Should().Be("John Doe");
        result[0].Email.Should().Be("john@example.com");
        result[1].Id.Should().Be(2);
        result[1].Name.Should().Be("Jane Smith");
        result[1].Email.Should().Be("jane@example.com");
    }

    [Fact]
    public void Parse_CollectionWithEscapedComma_ReturnsCorrectObject()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\n1,\"Doe, John\",john@example.com";

        // Act
        var result = formatter.Parse<Person>(csv);

        // Assert
        result.Should().NotBeNull();
        result.Id.Should().Be(1);
        result.Name.Should().Be("Doe, John");
        result.Email.Should().Be("john@example.com");
    }

    [Fact]
    public void Parse_CollectionWithEscapedQuotes_ReturnsCorrectObject()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\n1,\"John \"\"The Boss\"\" Doe\",john@example.com";

        // Act
        var result = formatter.Parse<Person>(csv);

        // Assert
        result.Should().NotBeNull();
        result.Id.Should().Be(1);
        result.Name.Should().Be("John \"The Boss\" Doe");
        result.Email.Should().Be("john@example.com");
    }

    [Fact]
    public void Parse_CollectionWithQuotedNewline_CountsRecordsNotLines()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\n1,\"Line1\nLine2\",a@example.com\n2,Jane,jane@example.com";

        // Act
        var result = formatter.ParseCollection<Person>(csv)?.ToList();

        // Assert
        result.Should().NotBeNull();
        result.Should().HaveCount(2);
        result![0].Name.Should().Be("Line1\nLine2");
        result[0].Email.Should().Be("a@example.com");
        result[1].Name.Should().Be("Jane");
    }

    [Fact]
    public void Format_FieldWithEmbeddedNewlineAndQuotes_RoundTrips()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var people = new[]
        {
            new Person { Id = 1, Name = "Line1\r\nLine2 \"Boss\"", Email = "a@example.com" },
            new Person { Id = 2, Name = "Lone\rCR", Email = "b@example.com" }
        };

        // Act
        var csv = formatter.Format<Person>(people);
        var result = formatter.ParseCollection<Person>(csv)?.ToList();

        // Assert
        result.Should().NotBeNull();
        result.Should().HaveCount(2);
        result![0].Name.Should().Be("Line1\r\nLine2 \"Boss\"");
        result[0].Email.Should().Be("a@example.com");
        result[1].Name.Should().Be("Lone\rCR");
        result[1].Email.Should().Be("b@example.com");
    }

    [Fact]
    public void Format_DecimalAndDateTimeUnderGermanCulture_RoundTripsWithInvariantValues()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var invoices = new[]
        {
            new Invoice { Id = 1, Amount = 12.5m, IssuedAt = new DateTime(2026, 12, 10, 9, 30, 15) }
        };
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        try
        {
            // Act
            var csv = formatter.Format<Invoice>(invoices);
            var result = formatter.ParseCollection<Invoice>(csv)?.ToList();

            // Assert
            csv.Should().Contain("12.5");
            csv.Should().NotContain("12,5");
            csv.Should().Contain("2026-12-10T09:30:15");
            result.Should().NotBeNull();
            result.Should().HaveCount(1);
            result![0].Amount.Should().Be(12.5m);
            result[0].IssuedAt.Should().Be(new DateTime(2026, 12, 10, 9, 30, 15));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Parse_DateTimeOffsetWithOffset_PreservesInstantAndOffset()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var issuedAt = new DateTimeOffset(2026, 12, 10, 9, 30, 15, TimeSpan.FromHours(2));
        var csv = $"Id,Amount,IssuedAt,OffsetAt\n1,1.5,2026-12-10T09:30:15,{issuedAt.ToString("O", CultureInfo.InvariantCulture)}";

        // Act
        var result = formatter.Parse<Invoice>(csv);

        // Assert
        result.Should().NotBeNull();
        result!.Amount.Should().Be(1.5m);
        result.OffsetAt.Should().Be(issuedAt);
    }

    [Fact]
    public void Parse_CollectionWithCustomDelimiter_ReturnsCorrectObjects()
    {
        // Arrange
        var formatter = new CsvFormatter(delimiter: ";");
        var csv = "Id;Name;Email\n1;John Doe;john@example.com";

        // Act
        var result = formatter.Parse<Person>(csv);

        // Assert
        result.Should().NotBeNull();
        result.Id.Should().Be(1);
        result.Name.Should().Be("John Doe");
        result.Email.Should().Be("john@example.com");
    }

    [Fact]
    public void Parse_CollectionWithWindowsLineEndings_ReturnsCorrectObjects()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\r\n1,John Doe,john@example.com\r\n2,Jane Smith,jane@example.com";

        // Act
        var result = formatter.ParseCollection<Person>(csv)?.ToList();

        // Assert
        result.Should().NotBeNull();
        result.Should().HaveCount(2);
    }

    [Fact]
    public void Parse_CollectionWithUnixLineEndings_ReturnsCorrectObjects()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\n1,John Doe,john@example.com\n2,Jane Smith,jane@example.com";

        // Act
        var result = formatter.ParseCollection<Person>(csv)?.ToList();

        // Assert
        result.Should().NotBeNull();
        result.Should().HaveCount(2);
    }

    [Fact]
    public void Parse_CollectionWithOldMacLineEndings_ReturnsCorrectObjects()
    {
        // Arrange
        var formatter = new CsvFormatter();
        var csv = "Id,Name,Email\r1,John Doe,john@example.com\r2,Jane Smith,jane@example.com";

        // Act
        var result = formatter.ParseCollection<Person>(csv)?.ToList();

        // Assert
        result.Should().NotBeNull();
        result.Should().HaveCount(2);
    }

    private class Person
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Email { get; set; }
    }

    private class Invoice
    {
        public int Id { get; set; }
        public decimal Amount { get; set; }
        public DateTime IssuedAt { get; set; }
        public DateTimeOffset OffsetAt { get; set; }
    }
}
