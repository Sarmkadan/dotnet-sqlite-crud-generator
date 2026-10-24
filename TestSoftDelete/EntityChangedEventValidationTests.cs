#nullable enable

// =============================================================================
// Author: Automated Test Generation
// =============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DotNet.SQLite.CrudGenerator.Events;
using DotNet.SQLite.CrudGenerator.Validation;
using FluentAssertions;
using Xunit;

namespace TestSoftDelete;

public sealed class EntityChangedEventValidationTests
{
    [Fact]
    public void Validate_ValidCreatedAndDeletedEvents_ReturnNoProblems()
    {
        var entity = new TestEntity { Id = 1, Name = "Widget" };
        var created = new EntityCreatedEvent<TestEntity>(Guid.NewGuid(), entity);
        var deleted = new EntityDeletedEvent<TestEntity>(Guid.NewGuid(), entity);

        created.Validate().IsValid.Should().BeTrue();
        created.IsValid().Should().BeTrue();
        deleted.Validate().IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_NullEvent_ThrowsArgumentNullException()
    {
        EntityCreatedEvent<TestEntity>? nullCreated = null;
        ProductSoldEvent? nullSold = null;

        Action validateCreated = () => nullCreated.Validate();
        Action validateSold = () => nullSold.Validate();

        validateCreated.Should().Throw<ArgumentNullException>();
        validateSold.Should().Throw<ArgumentNullException>();
        nullCreated.IsValid().Should().BeFalse();
        nullSold.IsValid().Should().BeFalse();
    }

    [Fact]
    public void Validate_CreatedEventWithEmptyIdAndBadTimestamps_ReportsEachProblem()
    {
        var invalid = new EntityCreatedEvent<TestEntity>(Guid.Empty, new TestEntity());
        SetOccurredAt(invalid, default);
        Messages(invalid.Validate()).Should().BeEquivalentTo(
            "AggregateId must be a non-empty GUID",
            "OccurredAt must be set to a non-default DateTime");

        var evt = ValidCreated();
        SetOccurredAt(evt, DateTime.UtcNow.AddMinutes(4));
        evt.Validate().IsValid.Should().BeTrue("a few minutes of clock skew is allowed");
        SetOccurredAt(evt, DateTime.UtcNow.AddHours(1));
        Messages(evt.Validate()).Should().Equal("OccurredAt cannot be in the future");
        SetOccurredAt(evt, DateTime.UtcNow.AddYears(-2));
        Messages(evt.Validate()).Should().Equal("OccurredAt cannot be more than one year in the past");
    }

    [Fact]
    public void Validate_UpdatedEventWithMissingChangesAndOldEntity_ReportsProblems()
    {
        var updated = new EntityUpdatedEvent<TestEntity>(Guid.NewGuid(), new TestEntity { Id = 1 });
        Messages(updated.Validate()).Should().BeEquivalentTo(
            "Changes dictionary cannot be empty",
            "OldEntity cannot be null");

        updated.Changes = null!;
        Messages(updated.Validate()).Should().Contain("Changes dictionary cannot be null");

        updated.Changes = new Dictionary<string, (object? OldValue, object? NewValue)> { ["  "] = (1, 2) };
        Messages(updated.Validate()).Should().BeEquivalentTo(
            "Change key cannot be null, empty, or whitespace",
            "OldEntity cannot be null");

        updated.OldEntity = new TestEntity { Id = 0 };
        updated.Changes = new Dictionary<string, (object? OldValue, object? NewValue)> { ["Id"] = (0, 1) };
        updated.IsValid().Should().BeTrue();
    }

    [Fact]
    public void Validate_BaseEventEntityTypeBoundaries_ReportsLengthAndNullEntity()
    {
        new StubChangedEvent(new string('x', 200), new TestEntity()).Validate().IsValid.Should().BeTrue();
        Messages(new StubChangedEvent(new string('x', 201), null).Validate())
            .Should().Equal("EntityType cannot exceed 200 characters", "Entity cannot be null");
        Messages(new StubChangedEvent("   ", new TestEntity()).Validate())
            .Should().Equal("EntityType cannot be null, empty, or whitespace");
    }

    [Fact]
    public void Validate_BulkEvent_ReportsCountOperationAndEntityProblems()
    {
        var empty = new BulkEntityChangedEvent<TestEntity>(0, "", new List<TestEntity>());
        Messages(empty.Validate()).Should().BeEquivalentTo(
            "Count must be a positive integer",
            "Operation cannot be null, empty, or whitespace",
            "Entities list cannot be empty when Count is positive");

        var mismatch = new BulkEntityChangedEvent<TestEntity>(2, "Insert", new List<TestEntity> { new TestEntity() });
        Messages(mismatch.Validate()).Should().Equal("Entities list count must match Count property");

        var withNull = new BulkEntityChangedEvent<TestEntity>(2, "Insert", new List<TestEntity> { new TestEntity(), null! });
        Messages(withNull.Validate()).Should().Equal("Entities[1] cannot be null");

        var longOperation = new BulkEntityChangedEvent<TestEntity>(1, new string('o', 101), new List<TestEntity> { new TestEntity() });
        Messages(longOperation.Validate()).Should().Equal("Operation cannot exceed 100 characters");

        var valid = new BulkEntityChangedEvent<TestEntity>(2, "Insert", new List<TestEntity> { new TestEntity(), new TestEntity() });
        valid.IsValid().Should().BeTrue();
    }

    [Fact]
    public void Validate_ProductEvents_EnforceQuantityAndRevenueBoundaries()
    {
        new ProductRestockedEvent(1, 5, 5).Validate().IsValid.Should().BeTrue();
        Messages(new ProductRestockedEvent(1, 5, 3).Validate()).Should().Equal("NewQuantity cannot be less than QuantityAdded");
        Messages(new ProductRestockedEvent(0, -1, 0).Validate()).Should().BeEquivalentTo(
            "ProductId must be a positive integer",
            "QuantityAdded cannot be negative",
            "AggregateId must be a non-empty GUID");

        new ProductSoldEvent(1, 1, 0m, 0).Validate().IsValid.Should().BeTrue();
        Messages(new ProductSoldEvent(1, 0, -0.01m, -1).Validate()).Should().Equal(
            "QuantitySold must be a positive integer",
            "Revenue cannot be negative",
            "RemainingQuantity cannot be negative");
    }

    [Fact]
    public void EnsureValid_InvalidOrNullEvent_ThrowsExpectedException()
    {
        var invalid = new EntityCreatedEvent<TestEntity>(Guid.Empty, new TestEntity());
        Action act = () => invalid.EnsureValid();
        act.Should().Throw<ValidationException>()
            .Which.Message.Should().Contain("EntityCreatedEvent validation failed").And.Contain("AggregateId must be a non-empty GUID");

        var valid = ValidCreated();
        Action ok = () => valid.EnsureValid();
        ok.Should().NotThrow();

        EntityCreatedEvent<TestEntity>? nothing = null;
        Action nul = () => nothing.EnsureValid();
        nul.Should().Throw<ArgumentNullException>();
    }

    private static EntityCreatedEvent<TestEntity> ValidCreated()
        => new(Guid.NewGuid(), new TestEntity { Id = 1 });

    private static List<string> Messages(ValidationResult result)
        => result.Select(p => p.Message).ToList();

    private static void SetOccurredAt(DomainEvent evt, DateTime occurredAt)
        => typeof(DomainEvent)
            .GetProperty(nameof(DomainEvent.OccurredAt), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(evt, occurredAt);

    private sealed class TestEntity
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private sealed class StubChangedEvent : EntityChangedEvent<TestEntity>
    {
        public StubChangedEvent(string entityType, TestEntity? entity)
        {
            EntityType = entityType;
            Entity = entity;
        }
    }
}
