#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Reflection;
using Microsoft.Data.Sqlite;
using DotNet.SQLite.CrudGenerator.Data;
using DotNet.SQLite.CrudGenerator.Exceptions;
using DotNet.SQLite.CrudGenerator.Models;
using FluentAssertions;
using FluentAssertions.Primitives; // Added
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests;

/// <summary>
/// Provides integration tests for repository operations against an in-memory SQLite database.
/// </summary>
public sealed class RepositoryIntegrationTests : IDisposable
{
    private DatabaseConnection _databaseConnection;
    private ConcreteProductRepository _productRepository;
    private ConcreteUserRepository _userRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="RepositoryIntegrationTests"/> class,
    /// setting up an in-memory database and repositories for products and users.
    /// </summary>
    public RepositoryIntegrationTests()
    {
        _databaseConnection = new DatabaseConnection("Data Source=:memory:");
        _productRepository = new ConcreteProductRepository(_databaseConnection);
        _userRepository = new ConcreteUserRepository(_databaseConnection);
        _databaseConnection.InitializeDatabaseAsync(true).GetAwaiter().GetResult();
        SeedCategories();
    }

    /// <summary>
    /// Seeds the categories referenced by product fixtures, since Products.CategoryId
    /// has a foreign key constraint against Categories(Id).
    /// </summary>
    private void SeedCategories()
    {
        using var command = _databaseConnection.Connection.CreateCommand();
        command.CommandText = @"
            INSERT INTO Categories (Id, Name, DisplayOrder, IsActive, CreatedAt, UpdatedAt)
            VALUES
                (1, 'Category 1', 0, 1, datetime('now'), datetime('now')),
                (2, 'Category 2', 0, 1, datetime('now'), datetime('now')),
                (3, 'Category 3', 0, 1, datetime('now'), datetime('now'));";
        command.ExecuteNonQuery();
    }

    private void CreateTables()
    {
        // Tables are now created by DatabaseConnection.InitializeDatabaseAsync()
        // This method can be empty or removed.
    }

    /// <summary>
    /// Disposes the in-memory database connection.
    /// </summary>
    public void Dispose()
    {
        _databaseConnection.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Verifies that adding a product persists it in the database and that the returned entity contains a generated Id.
    /// </summary>
    [Fact]
    public async Task AddAsync_AddsProductToDatabase()
    {
        // Arrange
        var product = new Product
        {
            Name = "Test Product",
            Sku = "TP-001",
            CategoryId = 1,
            Price = 10.00m,
            Cost = 5.00m,
            StockQuantity = 100,
            ReorderLevel = 10,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        // Act
        var addedProduct = await _productRepository.AddAsync(product);

        // Assert
        addedProduct.Should().NotBeNull();
        addedProduct.Id.Should().BeGreaterThan(0);
        var retrievedProduct = await _productRepository.GetByIdAsync(addedProduct.Id);
        retrievedProduct.Should().BeEquivalentTo(addedProduct, options => options.Excluding(p => p.CreatedAt).Excluding(p => p.UpdatedAt));
    }

    /// <summary>
    /// Verifies that retrieving a product by its Id returns the correct entity.
    /// </summary>
    [Fact]
    public async Task GetByIdAsync_RetrievesCorrectProduct()
    {
        // Arrange
        var product = new Product
        {
            Name = "Another Product",
            Sku = "AP-002",
            CategoryId = 2,
            Price = 20.00m,
            Cost = 10.00m,
            StockQuantity = 50,
            ReorderLevel = 5,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        var addedProduct = await _productRepository.AddAsync(product);

        // Act
        var retrievedProduct = await _productRepository.GetByIdAsync(addedProduct.Id);

        // Assert
        retrievedProduct.Should().NotBeNull();
        retrievedProduct.Id.Should().Be(addedProduct.Id);
        retrievedProduct.Name.Should().Be("Another Product");
    }

    /// <summary>
    /// Verifies that updating a product modifies its fields in the database.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_UpdatesProductInDatabase()
    {
        // Arrange
        var product = new Product
        {
            Name = "Old Name",
            Sku = "ON-003",
            CategoryId = 1,
            Price = 15.00m,
            Cost = 7.50m,
            StockQuantity = 75,
            ReorderLevel = 8,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        var addedProduct = await _productRepository.AddAsync(product);
        addedProduct.Name = "New Name";
        addedProduct.Price = 25.00m;

        // Act
        var result = await _productRepository.UpdateAsync(addedProduct);

        // Assert
        result.Should().BeTrue();
        var updatedProduct = await _productRepository.GetByIdAsync(addedProduct.Id);
        updatedProduct.Name.Should().Be("New Name");
        updatedProduct.Price.Should().Be(25.00m);
    }

    /// <summary>
    /// Verifies that deleting a product removes it from the database.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_RemovesProductFromDatabase()
    {
        // Arrange
        var product = new Product
        {
            Name = "Product to Delete",
            Sku = "PD-004",
            CategoryId = 3,
            Price = 50.00m,
            Cost = 25.00m,
            StockQuantity = 20,
            ReorderLevel = 2,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        var addedProduct = await _productRepository.AddAsync(product);

        // Act
        var result = await _productRepository.DeleteAsync(addedProduct.Id);

        // Assert
        result.Should().BeTrue();
        var retrievedProduct = await _productRepository.GetByIdAsync(addedProduct.Id);
        retrievedProduct.Should().BeNull();
    }

    /// <summary>
    /// Verifies that retrieving all products returns the correct number of entities.
    /// </summary>
    [Fact]
    public async Task GetAllAsync_ReturnsAllProducts()
    {
        // Arrange
        await _productRepository.AddAsync(new Product { Name = "P1", Sku = "S1", CategoryId = 1, Price = 1, Cost = 1, StockQuantity = 1, ReorderLevel = 1, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await _productRepository.AddAsync(new Product { Name = "P2", Sku = "S2", CategoryId = 1, Price = 1, Cost = 1, StockQuantity = 1, ReorderLevel = 1, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });

        // Act
        var products = await _productRepository.GetAllAsync();

        // Assert
        products.Should().HaveCount(2);
    }

    /// <summary>
    /// Verifies that adding a batch inserts every entity and returns each one with its generated Id.
    /// </summary>
    [Fact]
    public async Task AddRangeAsync_InsertsAllEntitiesAndReturnsThemWithIds()
    {
        // Arrange
        var products = new[] { NewProduct("RG-001"), NewProduct("RG-002"), NewProduct("RG-003") };

        // Act
        var results = (await _productRepository.AddRangeAsync(products)).ToList();

        // Assert
        results.Should().HaveCount(3);
        results.Select(p => p.Id).Should().OnlyContain(id => id > 0).And.OnlyHaveUniqueItems();
        results.Select(p => p.Sku).Should().BeEquivalentTo(new[] { "RG-001", "RG-002", "RG-003" });
        (await CountProductsAsync()).Should().Be(3);
    }

    /// <summary>
    /// Verifies that a UNIQUE violation in the middle of a batch rolls back the rows already inserted
    /// and reports the entity that actually failed, not the first entity in the batch.
    /// </summary>
    [Fact]
    public async Task AddRangeAsync_UniqueViolationInMiddle_RollsBackAllRowsAndReportsFailingEntity()
    {
        // Arrange: the second "DUP-B" (index 3) is the one that violates UNIQUE(Sku)
        var products = new[] { NewProduct("DUP-A"), NewProduct("DUP-B"), NewProduct("DUP-C"), NewProduct("DUP-B"), NewProduct("DUP-D") };

        // Act
        Func<Task> act = () => _productRepository.AddRangeAsync(products);

        // Assert
        var assertion = await act.Should().ThrowAsync<RepositoryException>();
        assertion.Which.Message.Should().Contain("SKU=DUP-B").And.NotContain("SKU=DUP-A");
        (await CountProductsAsync()).Should().Be(0);

        // The connection must not be left inside a transaction: a later single insert still succeeds.
        await _productRepository.AddAsync(NewProduct("AFTER"));
        (await CountProductsAsync()).Should().Be(1);
    }

    /// <summary>
    /// Verifies that cancelling while a batch is being written rolls back the rows inserted before the cancellation.
    /// </summary>
    [Fact]
    public async Task AddRangeAsync_CancelledMidBatch_RollsBackInsertedRows()
    {
        // Arrange: cancellation is requested while the second entity is being bound, after the first insert
        using var cancellation = new CancellationTokenSource();
        var products = new[] { NewProduct("CX-001"), NewProduct("CX-002"), NewProduct("CX-003") };
        var repository = new CancelAtEntityProductRepository(_databaseConnection, cancellation, products[1]);

        // Act
        Func<Task> act = () => repository.AddRangeAsync(products, cancellation.Token);

        // Assert
        var assertion = await act.Should().ThrowAsync<RepositoryException>();
        assertion.Which.InnerException.Should().BeAssignableTo<OperationCanceledException>();
        (await CountProductsAsync()).Should().Be(0);
    }

    /// <summary>
    /// Verifies that an entity added after the cache is loaded is visible to GetAllAsync without a reload.
    /// </summary>
    [Fact]
    public async Task GetAllAsync_AfterAddAsync_ReflectsAddedEntity()
    {
        // Arrange: load the cache first
        (await _productRepository.GetAllAsync()).Should().BeEmpty();

        // Act
        var added = await _productRepository.AddAsync(NewProduct("CA-001"));

        // Assert
        var all = (await _productRepository.GetAllAsync()).ToList();
        all.Should().HaveCount(1);
        all[0].Id.Should().Be(added.Id);
        all[0].Sku.Should().Be("CA-001");
    }

    /// <summary>
    /// Verifies that an entity updated after the cache is loaded is reflected by GetAllAsync without a reload.
    /// </summary>
    [Fact]
    public async Task GetAllAsync_AfterUpdateAsync_ReflectsUpdatedEntity()
    {
        // Arrange: cache loaded with two entities
        var first = await _productRepository.AddAsync(NewProduct("CU-001"));
        await _productRepository.AddAsync(NewProduct("CU-002"));
        (await _productRepository.GetAllAsync()).Should().HaveCount(2);
        first.Name = "Renamed";
        first.Price = 99.5m;

        // Act
        var result = await _productRepository.UpdateAsync(first);

        // Assert
        result.Should().BeTrue();
        var all = (await _productRepository.GetAllAsync()).ToList();
        all.Should().HaveCount(2);
        var updated = all.Single(p => p.Id == first.Id);
        updated.Name.Should().Be("Renamed");
        updated.Price.Should().Be(99.5m);
    }

    /// <summary>
    /// Verifies that an entity deleted after the cache is loaded is removed from GetAllAsync without a reload.
    /// </summary>
    [Fact]
    public async Task GetAllAsync_AfterDeleteAsync_ExcludesDeletedEntity()
    {
        // Arrange: cache loaded with two entities
        var doomed = await _productRepository.AddAsync(NewProduct("CD-001"));
        var survivor = await _productRepository.AddAsync(NewProduct("CD-002"));
        (await _productRepository.GetAllAsync()).Should().HaveCount(2);

        // Act
        var result = await _productRepository.DeleteAsync(doomed.Id);

        // Assert
        result.Should().BeTrue();
        var all = (await _productRepository.GetAllAsync()).ToList();
        all.Should().ContainSingle().Which.Id.Should().Be(survivor.Id);
    }

    /// <summary>
    /// Verifies that GetByIdAsync evicts a row that was deleted directly in SQL, so a later GetAllAsync excludes it.
    /// </summary>
    [Fact]
    public async Task GetByIdAsync_ExternallyDeletedRow_IsEvictedFromCache()
    {
        // Arrange: cache loaded with two entities, then one is deleted behind the repository's back
        var external = await _productRepository.AddAsync(NewProduct("EX-001"));
        var kept = await _productRepository.AddAsync(NewProduct("EX-002"));
        (await _productRepository.GetAllAsync()).Should().HaveCount(2);
        await ExecuteSqlAsync($"DELETE FROM Products WHERE Id = {external.Id}");

        // Act
        var lookup = await _productRepository.GetByIdAsync(external.Id);
        var all = (await _productRepository.GetAllAsync()).ToList();

        // Assert
        lookup.Should().BeNull();
        all.Should().ContainSingle().Which.Id.Should().Be(kept.Id);
    }

    /// <summary>
    /// Verifies that a sequence returned by GetAllAsync is a snapshot that later writes do not change.
    /// </summary>
    [Fact]
    public async Task GetAllAsync_ReturnedSequence_IsNotAffectedByLaterChanges()
    {
        // Arrange
        await _productRepository.AddAsync(NewProduct("SN-001"));
        await _productRepository.AddAsync(NewProduct("SN-002"));
        var returned = await _productRepository.GetAllAsync();

        // Act: attempt to mutate the returned list, then write through the repository
        Action mutate = () => ((IList<Product>)returned).Add(NewProduct("SN-MUT"));
        mutate.Should().Throw<NotSupportedException>();
        await _productRepository.AddAsync(NewProduct("SN-003"));

        // Assert
        returned.Should().HaveCount(2);
        returned.Select(p => p.Sku).Should().BeEquivalentTo(new[] { "SN-001", "SN-002" });
        (await _productRepository.GetAllAsync()).Should().HaveCount(3);
    }

    /// <summary>
    /// Verifies that concurrent AddAsync calls interleaved with GetAllAsync leave the cache consistent with the database.
    /// </summary>
    [Fact]
    public async Task AddAsync_ConcurrentWithGetAllAsync_CacheCountMatchesDatabase()
    {
        // Arrange
        var adds = Enumerable.Range(0, 25).Select(i => _productRepository.AddAsync(NewProduct($"CC-{i:D3}")));
        var reads = Enumerable.Range(0, 25).Select(_ => _productRepository.GetAllAsync());

        // Act
        var operations = adds.Cast<Task>().Concat(reads).ToArray();
        await Task.WhenAll(operations);

        // Assert
        var cachedCount = (await _productRepository.GetAllAsync()).Count();
        var dbCount = await CountProductsAsync();
        dbCount.Should().Be(25);
        cachedCount.Should().Be((int)dbCount);
        (await _productRepository.SaveChangesAsync()).Should().Be((int)dbCount);
    }

    /// <summary>
    /// Verifies that updating an Id that does not exist throws a RepositoryException identifying the missing entity.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_NonExistentId_ThrowsRepositoryException()
    {
        // Arrange
        var missing = NewProduct("NX-001");
        missing.Id = 999;

        // Act
        Func<Task> act = () => _productRepository.UpdateAsync(missing);

        // Assert
        var assertion = await act.Should().ThrowAsync<RepositoryException>();
        assertion.Which.EntityType.Should().Be(nameof(Product));
        assertion.Which.EntityId.Should().Be(999);
    }

    /// <summary>
    /// Verifies that inserting a duplicate UNIQUE value throws a RepositoryException reporting a duplicate key,
    /// and leaves the cache unchanged.
    /// </summary>
    [Fact]
    public async Task AddAsync_DuplicateUniqueValue_ThrowsDuplicateKeyRepositoryException()
    {
        // Arrange
        await _productRepository.AddAsync(NewProduct("UQ-001"));
        (await _productRepository.GetAllAsync()).Should().HaveCount(1);

        // Act
        Func<Task> act = () => _productRepository.AddAsync(NewProduct("UQ-001"));

        // Assert
        var assertion = await act.Should().ThrowAsync<RepositoryException>();
        assertion.Which.EntityType.Should().Be(nameof(Product));
        assertion.Which.Message.Should().Contain("already exists");
        (await CountProductsAsync()).Should().Be(1);
        (await _productRepository.GetAllAsync()).Should().HaveCount(1);
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var command = _databaseConnection.Connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static Product NewProduct(string sku) => new()
    {
        Name = $"Product {sku}",
        Sku = sku,
        CategoryId = 1,
        Price = 1m,
        Cost = 1m,
        StockQuantity = 1,
        ReorderLevel = 1,
        IsActive = true,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    private async Task<long> CountProductsAsync()
    {
        using var command = _databaseConnection.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Products";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// Product repository that requests cancellation when the given entity is bound for insert,
    /// letting tests cancel a batch between two inserts.
    /// </summary>
    private sealed class CancelAtEntityProductRepository : Repository<Product, int>
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly Product _cancelAt;

        public CancelAtEntityProductRepository(DatabaseConnection database, CancellationTokenSource cancellation, Product cancelAt)
            : base(database)
        {
            _cancellation = cancellation;
            _cancelAt = cancelAt;
        }

        protected override object? GetPropertyValue(Product entity, PropertyInfo property)
        {
            if (ReferenceEquals(entity, _cancelAt))
                _cancellation.Cancel();

            return base.GetPropertyValue(entity, property);
        }
    }
}
