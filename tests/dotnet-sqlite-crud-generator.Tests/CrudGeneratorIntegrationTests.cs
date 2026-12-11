#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DotNet.SQLite.CrudGenerator.Attributes;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests
{
    /// <summary>
    /// Provides integration tests for CrudGenerator that run end-to-end against a real temporary SQLite database.
    /// </summary>
    public sealed class CrudGeneratorIntegrationTests : IDisposable
    {
        private readonly string _testOutputPath;
        private readonly string _testDbPath;
        private readonly GenerationService _generationService;
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="CrudGeneratorIntegrationTests"/> class.
        /// </summary>
        public CrudGeneratorIntegrationTests()
        {
            // Create unique temporary paths for this test run
            var tempDir = Path.Combine(Path.GetTempPath(), "CrudGeneratorTests", Guid.NewGuid().ToString());
            _testOutputPath = Path.Combine(tempDir, "Generated");
            _testDbPath = Path.Combine(tempDir, "TestDatabase.db");

            // Ensure directories exist
            Directory.CreateDirectory(_testOutputPath);

            // Initialize the generation service
            _generationService = new GenerationService(_testOutputPath);

            // Debug: Output the paths
            Console.WriteLine($"Test output path: {_testOutputPath}");
            Console.WriteLine($"Test DB path: {_testDbPath}");
        }

        /// <summary>
        /// Disposes of the test resources.
        /// </summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                // Clean up temporary files and directories
                if (Directory.Exists(Path.GetDirectoryName(_testOutputPath)!))
                {
                    Directory.Delete(Path.GetDirectoryName(_testOutputPath)!, true);
                }

                _disposed = true;
            }
        }

        /// <summary>
        /// Tests that CrudGenerator can generate code for entities based on existing SQLite tables.
        /// </summary>
        [Fact]
        public async Task CrudGenerator_EndToEnd_WithSqliteDatabase_GeneratesCorrectCode()
        {
            // Arrange - Create SQLite database with tables
            await CreateTestDatabaseAsync();

            // Debug: Check namespaces
            Console.WriteLine($"Customer namespace: {typeof(IntegrationModels.Customer).Namespace}");
            Console.WriteLine($"Order namespace: {typeof(IntegrationModels.Order).Namespace}");

            // Act - Generate code for our test entities
            var customerRepositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(typeof(IntegrationModels.Customer));
            var orderRepositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(typeof(IntegrationModels.Order));
            var customerMigrationPath = await _generationService.GenerateMigrationAsync(typeof(IntegrationModels.Customer), "CreateCustomerTable");
            var orderMigrationPath = await _generationService.GenerateMigrationAsync(typeof(IntegrationModels.Order), "CreateOrderTable");

            // Debug: Write generated content to files for inspection
            await File.WriteAllTextAsync(Path.Combine(_testOutputPath, "Debug_CustomerRepository.txt"), await File.ReadAllTextAsync(customerRepositoryPath));
            await File.WriteAllTextAsync(Path.Combine(_testOutputPath, "Debug_OrderRepository.txt"), await File.ReadAllTextAsync(orderRepositoryPath));
            await File.WriteAllTextAsync(Path.Combine(_testOutputPath, "Debug_CustomerMigration.txt"), await File.ReadAllTextAsync(customerMigrationPath));
            await File.WriteAllTextAsync(Path.Combine(_testOutputPath, "Debug_OrderMigration.txt"), await File.ReadAllTextAsync(orderMigrationPath));

            // Assert - Files were created
            File.Exists(customerRepositoryPath).Should().BeTrue();
            File.Exists(orderRepositoryPath).Should().BeTrue();
            File.Exists(customerMigrationPath).Should().BeTrue();
            File.Exists(orderMigrationPath).Should().BeTrue();

            // Assert - Correct file names (one repository file and one migration file per table)
            Path.GetFileName(customerRepositoryPath).Should().Be("ICustomerRepository.cs");
            Path.GetFileName(orderRepositoryPath).Should().Be("IOrderRepository.cs");
            Path.GetFileName(customerMigrationPath)!.Should().EndWith("_CreateCustomerTable.sql");
            Path.GetFileName(orderMigrationPath)!.Should().EndWith("_CreateOrderTable.sql");

            // Assert - Generated repository interfaces contain expected content
            var customerContent = await File.ReadAllTextAsync(customerRepositoryPath);
            var orderContent = await File.ReadAllTextAsync(orderRepositoryPath);

            // Debug: Output the generated content to see what's missing
            Console.WriteLine($"Customer file content:{Environment.NewLine}{customerContent}");
            Console.WriteLine($"Order file content:{Environment.NewLine}{orderContent}");

            customerContent.Should().Contain("namespace DotNet.SQLite.CrudGenerator.Repositories;");
            customerContent.Should().Contain("public interface ICustomerRepository");
            customerContent.Should().Contain("Task<Customer?> GetByIdAsync(int id, CancellationToken cancellationToken = default);");
            customerContent.Should().Contain("Task<IEnumerable<Customer>> GetAllAsync(CancellationToken cancellationToken = default);");
            customerContent.Should().Contain("Task<Customer> AddAsync(Customer entity, CancellationToken cancellationToken = default);");
            customerContent.Should().Contain("Task<bool> UpdateAsync(Customer entity, CancellationToken cancellationToken = default);");
            customerContent.Should().Contain("Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);");

            orderContent.Should().Contain("namespace DotNet.SQLite.CrudGenerator.Repositories;");
            orderContent.Should().Contain("public interface IOrderRepository");
            orderContent.Should().Contain("Task<Order?> GetByIdAsync(int id, CancellationToken cancellationToken = default);");
            orderContent.Should().Contain("Task<IEnumerable<Order>> GetAllAsync(CancellationToken cancellationToken = default);");
            orderContent.Should().Contain("Task<Order> AddAsync(Order entity, CancellationToken cancellationToken = default);");
            orderContent.Should().Contain("Task<bool> UpdateAsync(Order entity, CancellationToken cancellationToken = default);");
            orderContent.Should().Contain("Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);");

            // Assert - Generated migrations contain expected SQL
            var customerMigrationContent = await File.ReadAllTextAsync(customerMigrationPath);
            var orderMigrationContent = await File.ReadAllTextAsync(orderMigrationPath);

            customerMigrationContent.Should().Contain("CREATE TABLE IF NOT EXISTS Customers (");
            customerMigrationContent.Should().Contain("Id INTEGER PRIMARY KEY AUTOINCREMENT");
            customerMigrationContent.Should().Contain("Name TEXT NOT NULL");
            customerMigrationContent.Should().Contain("Balance REAL");

            orderMigrationContent.Should().Contain("CREATE TABLE IF NOT EXISTS Orders (");
            orderMigrationContent.Should().Contain("Id INTEGER PRIMARY KEY AUTOINCREMENT");
            orderMigrationContent.Should().Contain("CustomerId INTEGER NOT NULL");
            orderMigrationContent.Should().Contain("OrderNumber TEXT NOT NULL");
            orderMigrationContent.Should().Contain("Status INTEGER NOT NULL");
            orderMigrationContent.Should().Contain("TotalAmount REAL NOT NULL");
            orderMigrationContent.Should().Contain("TaxAmount REAL NOT NULL");
            orderMigrationContent.Should().Contain("DiscountAmount REAL NOT NULL");
            orderMigrationContent.Should().Contain("Notes TEXT");
            orderMigrationContent.Should().Contain("ShippingAddress TEXT");
            orderMigrationContent.Should().Contain("BillingAddress TEXT");
            orderMigrationContent.Should().Contain("ItemCount INTEGER NOT NULL");
            orderMigrationContent.Should().Contain("CreatedAt TEXT NOT NULL");
            orderMigrationContent.Should().Contain("UpdatedAt TEXT NOT NULL");
            orderMigrationContent.Should().Contain("ShippedAt TEXT");
            orderMigrationContent.Should().Contain("DeliveredAt TEXT");

            // Act & Assert - Verify generated code compiles successfully
            await VerifyGeneratedCodeCompilesAsync(new[] { customerRepositoryPath, orderRepositoryPath });
        }

        /// <summary>
        /// Tests that the default repository implementation (no soft-delete, single int key) compiles together with its interface.
        /// </summary>
        [Fact]
        public async Task GenerateRepositoryImplementation_DefaultCustomer_CompilesWithInterface()
        {
            // Arrange
            // Act
            var interfacePath = await _generationService.GenerateRepositoryInterfaceAsync(typeof(IntegrationModels.Customer));
            var implementationPath = await _generationService.GenerateRepositoryImplementationAsync(typeof(IntegrationModels.Customer));

            // Assert
            Path.GetFileName(implementationPath).Should().Be("CustomerRepository.cs");

            await VerifyGeneratedCodeCompilesAsync(new[] { interfacePath, implementationPath });
        }

        /// <summary>
        /// Tests that the generated soft-delete repository implementation compiles together with its interface.
        /// </summary>
        [Fact]
        public async Task GenerateRepositoryImplementation_SoftDeleteEnabled_CompilesWithInterface()
        {
            // Arrange
            var softDeleteService = new GenerationService(_testOutputPath, new SoftDeleteOptions { Enabled = true });

            // Act
            var interfacePath = await softDeleteService.GenerateRepositoryInterfaceAsync(typeof(IntegrationModels.SoftDeletableProduct));
            var implementationPath = await softDeleteService.GenerateRepositoryImplementationAsync(typeof(IntegrationModels.SoftDeletableProduct));

            // Assert
            var implementationContent = await File.ReadAllTextAsync(implementationPath);
            implementationContent.Should().Contain("WHERE IsDeleted = @active");
            implementationContent.Should().NotContain("EF.Property");
            implementationContent.Should().NotContain("_softDeleteOptions");
            implementationContent.Should().NotContain("\\\"");

            await VerifyGeneratedCodeCompilesAsync(new[] { interfacePath, implementationPath });
        }

        /// <summary>
        /// Tests that the generated composite-key repository implementation compiles together with its interface.
        /// </summary>
        [Fact]
        public async Task GenerateRepositoryImplementation_CompositeKey_CompilesWithInterface()
        {
            // Arrange - UserRole has a (Guid, Guid) composite key

            // Act
            var interfacePath = await _generationService.GenerateRepositoryInterfaceAsync(typeof(IntegrationModels.UserRole));
            var implementationPath = await _generationService.GenerateRepositoryImplementationAsync(typeof(IntegrationModels.UserRole));

            // Assert
            var implementationContent = await File.ReadAllTextAsync(implementationPath);
            implementationContent.Should().Contain("Repository<UserRole, (Guid, Guid)>");
            implementationContent.Should().Contain("GetByIdAsync((Guid, Guid) id, CancellationToken cancellationToken = default)");
            implementationContent.Should().NotContain("\\\"");

            await VerifyGeneratedCodeCompilesAsync(new[] { interfacePath, implementationPath });
        }

        /// <summary>
        /// Creates a test SQLite database with Customers and Orders tables.
        /// </summary>
        private async Task CreateTestDatabaseAsync()
        {
            // Create the database file if it doesn't exist
            if (!File.Exists(_testDbPath))
            {
                File.Create(_testDbPath).Dispose();
            }

            // Create tables in the database
            await using var connection = new SqliteConnection($"Data Source={_testDbPath}");
            await connection.OpenAsync();

            // Create Customers table
            await using var createCustomersCmd = connection.CreateCommand();
            createCustomersCmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Customers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Balance REAL
            );";
            await createCustomersCmd.ExecuteNonQueryAsync();

            // Create Orders table with foreign key to Customers
            await using var createOrdersCmd = connection.CreateCommand();
            createOrdersCmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Orders (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                CustomerId INTEGER NOT NULL,
                OrderNumber TEXT NOT NULL,
                Status TEXT NOT NULL,
                TotalAmount REAL NOT NULL,
                TaxAmount REAL NOT NULL,
                DiscountAmount REAL NOT NULL,
                Notes TEXT,
                ShippingAddress TEXT,
                BillingAddress TEXT,
                ItemCount INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL,
                ShippedAt TEXT,
                DeliveredAt TEXT,
                FOREIGN KEY (CustomerId) REFERENCES Customers(Id)
            );";
            await createOrdersCmd.ExecuteNonQueryAsync();

            await connection.CloseAsync();
        }

        /// <summary>
        /// Verifies that the generated C# code compiles successfully using Roslyn.
        /// </summary>
        private async Task VerifyGeneratedCodeCompilesAsync(string[] filePaths)
        {
            // Parse the generated files
            var syntaxTrees = new List<SyntaxTree>();
            foreach (var filePath in filePaths)
            {
                var code = await File.ReadAllTextAsync(filePath);
                var tree = CSharpSyntaxTree.ParseText(code);
                syntaxTrees.Add(tree);
            }

            // Create a compilation with necessary references
            // Reference the full shared framework (System.Runtime, System.Data.Common, ...) so that
            // generated implementations resolve the same types they would in a consuming project.
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
                .ToList();
            references.Add(MetadataReference.CreateFromFile(typeof(Microsoft.Data.Sqlite.SqliteConnection).Assembly.Location)); // Repository base uses Microsoft.Data.Sqlite
            references.Add(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Logging.ILogger<>).Assembly.Location)); // ILogger<T> in generated constructors

            // Add references from the test project itself
            var testAssembly = Assembly.GetExecutingAssembly();
            references.Add(MetadataReference.CreateFromFile(testAssembly.Location));

            // Add reference to the main project (provides DatabaseConnection and Repository<T, TKey>)
            references.Add(MetadataReference.CreateFromFile(typeof(DotNet.SQLite.CrudGenerator.Data.Repository<,>).Assembly.Location));

            // Create the compilation
            var compilation = CSharpCompilation.Create(
                "GeneratedCodeTests",
                syntaxTrees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            // Emit to memory stream and check for diagnostics
            using var ms = new MemoryStream();
            var result = compilation.Emit(ms);

            // If there are compilation errors, fail the test with details
            if (!result.Success)
            {
                var failures = result.Diagnostics.Where(diagnostic =>
                    diagnostic.IsWarningAsError ||
                    diagnostic.Severity == DiagnosticSeverity.Error);

                var errorMessages = failures.Select(failure =>
                    $"#{failure.Id}: {failure.GetMessage()}");

                throw new Xunit.Sdk.XunitException(
                    $"Generated code failed to compile.{Environment.NewLine}" +
                    string.Join(Environment.NewLine, errorMessages));
            }
        }
    }

    namespace IntegrationModels
    {
        /// <summary>
        /// Test model for Customer entity.
        /// </summary>
        public class Customer
        {
            public int Id { get; set; }
            [System.ComponentModel.DataAnnotations.Required]
            public string Name { get; set; } = default!;
            public decimal? Balance { get; set; }
        }

        /// <summary>
        /// Test model for Order entity.
        /// </summary>
        public class Order
        {
            public int Id { get; set; }
            [System.ComponentModel.DataAnnotations.Required]
            public int CustomerId { get; set; }
            [System.ComponentModel.DataAnnotations.Required]
            public string OrderNumber { get; set; } = default!;
            public EntityStatus Status { get; set; } = EntityStatus.Pending;
            [Range(0.01, double.MaxValue, ErrorMessage = "Total amount must be greater than 0")]
            public decimal TotalAmount { get; set; }
            [Range(0, double.MaxValue, ErrorMessage = "Tax amount must be non-negative")]
            public decimal TaxAmount { get; set; }
            [Range(0, double.MaxValue, ErrorMessage = "Discount amount must be non-negative")]
            public decimal DiscountAmount { get; set; }
            [StringLength(500, ErrorMessage = "Notes must not exceed 500 characters")]
            public string? Notes { get; set; }
            [StringLength(255, ErrorMessage = "Shipping address must not exceed 255 characters")]
            public string? ShippingAddress { get; set; }
            [StringLength(255, ErrorMessage = "Billing address must not exceed 255 characters")]
            public string? BillingAddress { get; set; }
            public int ItemCount { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
            public DateTime? ShippedAt { get; set; }
            public DateTime? DeliveredAt { get; set; }
        }

        /// <summary>
        /// Test model for a soft-deletable entity.
        /// </summary>
        public class SoftDeletableProduct
        {
            public int Id { get; set; }
            public string Name { get; set; } = default!;
        }

        /// <summary>
        /// Test model for an entity with a composite primary key.
        /// </summary>
        public class UserRole
        {
            [CompositeKey(Order = 0)]
            public Guid UserId { get; set; }
            [CompositeKey(Order = 1)]
            public Guid RoleId { get; set; }
            public DateTime AssignedAt { get; set; }
        }

        public enum EntityStatus
        {
            Pending,
            Processing,
            Shipped,
            Delivered,
            Cancelled
        }
    }
}