// # DotNet SQLite CRUD Generator

## Getting started

Requires the .NET 10 SDK.

### Install

```bash
dotnet add package Zaiets.dotnet.sqlite.crud.generator --version 1.0.0
```

The project is packaged as a NuGet library (not a `dotnet tool`), so it is added as a normal package reference.

### Step 1: Generate code for an existing SQLite file

Create the model. The table name must be the class name plus `s` (`Customer` maps to `Customers`), because `Repository<T, TKey>` derives the table name that way. The generator does not create entity classes from the file's schema; `SchemaReader` only lists the tables.

```csharp
// Models/Customer.cs
namespace MyApp.Models;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
}
```

Replace `Program.cs` with the following, then run `dotnet run`. Change `app.db` to the path of your database. The file is created if it does not exist.

```csharp
// Program.cs
using DotNet.SQLite.CrudGenerator.Services;
using Microsoft.Data.Sqlite;
using MyApp.Models;

const string dbPath = "app.db";

// 1. Point at the existing SQLite file and list its tables
await using (var connection = new SqliteConnection($"Data Source={dbPath}"))
{
    await connection.OpenAsync();
    var tables = await new SchemaReader(connection).GetTableNamesAsync();
    Console.WriteLine($"Tables in {dbPath}: {string.Join(", ", tables)}");
}

// 2. Generate the repository interface, repository class and migration
var generator = new GenerationService("Generated");
await generator.GenerateRepositoryInterfaceAsync(typeof(Customer));
await generator.GenerateRepositoryImplementationAsync(typeof(Customer));
var migrationPath = await generator.GenerateMigrationAsync(typeof(Customer), "CreateCustomers");

// 3. Apply the migration (CREATE TABLE IF NOT EXISTS) to the database
await using (var connection = new SqliteConnection($"Data Source={dbPath}"))
{
    await connection.OpenAsync();
    using var command = connection.CreateCommand();
    command.CommandText = await File.ReadAllTextAsync(migrationPath);
    await command.ExecuteNonQueryAsync();
}

Console.WriteLine("Generated code written to ./Generated");
```

### Step 2: Use a generated repository

The `Generated/` folder is compiled automatically with the default project globbing. Replace `Program.cs` with the following, then run `dotnet run` again. `AddAsync`, `GetByIdAsync`, `UpdateAsync` and `DeleteAsync` are the generated repository's Insert, GetById, Update and Delete operations.

```csharp
// Program.cs
using DotNet.SQLite.CrudGenerator.Data;
using DotNet.SQLite.CrudGenerator.Repositories;
using MyApp.Models;

await using var db = new DatabaseConnection("Data Source=app.db");
await db.OpenAsync();

var customers = new CustomerRepository(db);

// Insert
var created = await customers.AddAsync(new Customer { Name = "Ada", Email = "ada@example.com" });
Console.WriteLine($"Inserted Id={created.Id}");

// GetById
var found = await customers.GetByIdAsync(created.Id);
Console.WriteLine($"Found: {found?.Name} <{found?.Email}>");

// Update
found!.Email = "ada@new.example.com";
Console.WriteLine($"Updated: {await customers.UpdateAsync(found)}");

// Delete
Console.WriteLine($"Deleted: {await customers.DeleteAsync(created.Id)}");
```

### Output folder structure

After step 1, the project looks like this:

```text
MyApp/
├── MyApp.csproj
├── Program.cs
├── Models/
│   └── Customer.cs
├── app.db
└── Generated/
    ├── ICustomerRepository.cs          # repository interface
    ├── CustomerRepository.cs           # repository class (Repository<Customer, int>)
    └── 20261018083620_CreateCustomers.sql  # CREATE TABLE IF NOT EXISTS Customers (...)
```

The migration file name starts with a timestamp, so each run of step 1 adds a new `.sql` file. Each run is safe to apply because the statement uses `IF NOT EXISTS`.

## ConfigurationExceptionValidation

`ConfigurationExceptionValidation` is a static utility class that provides validation helpers for configuration values used throughout the SQLite CRUD Generator. It offers methods to validate configuration names, values, connection strings, file paths, and timeout values, ensuring consistent error handling when configuration validation fails.

The class provides three main patterns for each validation scenario:
- `Validate()` methods that return a list of validation problems
- `IsValid()` methods that return a boolean indicating validity  
- `EnsureValid()` methods that throw exceptions when validation fails


Here's a realistic example demonstrating how to use `ConfigurationExceptionValidation` in a configuration setup scenario:

```csharp
using DotNet.SQLite.CrudGenerator.Exceptions;
using System;
using System.IO;

public class ConfigurationExample
{
    private const string ConnectionStringName = "DefaultConnection";
    private const string DatabaseFilePath = @"/var/data/myapp.db";
    private const int CommandTimeout = 30000;

    public static void ConfigureDatabase()
    {
        // Validate connection string name
        if (ConfigurationExceptionValidation.IsValidConnectionString(ConnectionStringName))
        {
            Console.WriteLine($"Connection string '{ConnectionStringName}' is valid");
        }
        else
        {
            var problems = ConfigurationExceptionValidation.ValidateConnectionString(ConnectionStringName);
            Console.WriteLine($"Connection string validation failed: {string.Join(", ", problems)}");
        }

        // Validate file path
        if (ConfigurationExceptionValidation.IsValidFilePath(DatabaseFilePath))
        {
            Console.WriteLine($"Database path '{DatabaseFilePath}' is valid");
        }
        else
        {
            var problems = ConfigurationExceptionValidation.ValidateFilePath(DatabaseFilePath);
            foreach (var problem in problems)
            {
                Console.WriteLine($"File path validation error: {problem}");
            }
        }

        // Validate timeout using EnsureValid pattern for immediate failure
        try
        {
            ConfigurationExceptionValidation.EnsureValid("CommandTimeout", CommandTimeout);
            Console.WriteLine($"Timeout {CommandTimeout}ms is valid");
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"Invalid timeout configuration: {ex.Message}");
        }

        // Validate configuration name and value pair
        var configName = "CacheSize";
        var configValue = "1024";
        
        var validationResults = ConfigurationExceptionValidation.Validate(configName, configValue);
        if (validationResults.Count == 0)
        {
            Console.WriteLine($"Configuration '{configName}' with value '{configValue}' is valid");
        }
        else
        {
            Console.WriteLine("Configuration validation errors:");
            foreach (var error in validationResults)
            {
                Console.WriteLine($"- {error}");
            }
        }
    }

    public static void Main()
    {
        ConfigureDatabase();
    }
}
```


This project is a .NET tool that generates a complete CRUD (Create, Read, Update, Delete) API for SQLite databases, including:

- Entity models
- Repository interfaces and implementations
- Service layer
- gRPC services
- Database migrations
- Unit tests

## Repository

`Repository<T, TKey>` is an abstract base class that implements the `IRepository<T, TKey>` interface, providing generic CRUD operations with caching for SQLite databases. It handles common database operations such as retrieving, adding, updating, and deleting entities, while also managing an in-memory cache to improve performance.

The class provides the following key methods:
- `GetByIdAsync`: Retrieves an entity by its ID.
- `GetAllAsync`: Retrieves all entities, with caching.
- `FindAsync`: Finds entities matching a predicate.
- `CountAsync`: Counts entities, optionally filtered by a predicate.
- `AddAsync`: Adds a new entity to the database.
- `AddRangeAsync`: Adds a collection of entities in a single transaction.
- `UpdateAsync`: Updates an existing entity.
- `DeleteAsync`: Deletes an entity by ID or by entity reference.
- `DeleteRangeAsync`: Deletes a collection of entities by IDs.
- `ExistsAsync`: Checks if an entity with the specified ID exists.
- `SaveChangesAsync`: Returns the number of entities in the cache (note: this method name is misleading; it does not actually save changes but returns the cache count).

Here's a realistic example demonstrating how to use a concrete repository implementation (e.g., for a `User` entity) in a service class:

```csharp
using DotNet.SQLite.CrudGenerator.Data;
using DotNet.SQLite.CrudGenerator.Interfaces;
using DotNet.SQLite.CrudGenerator.Models;
using System.Threading.Tasks;

public class UserService
{
    private readonly IRepository<User, int> _userRepository;

    public UserService(IRepository<User, int> userRepository)
    {
        _userRepository = userRepository;
    }

    public async Task<User?> GetUserByIdAsync(int userId)
    {
        return await _userRepository.GetByIdAsync(userId);
    }

    public async Task<IEnumerable<User>> GetAllUsersAsync()
    {
        return await _userRepository.GetAllAsync();
    }

    public async Task<User> CreateUserAsync(User user)
    {
        return await _userRepository.AddAsync(user);
    }

    public async Task<bool> UpdateUserAsync(User user)
    {
        return await _userRepository.UpdateAsync(user);
    }

    public async Task<bool> DeleteUserAsync(int userId)
    {
        return await _userRepository.DeleteAsync(userId);
    }
}
```

## Features

- Automatic code generation from database schema
- Support for multiple output formats (C# classes, SQL migrations, gRPC services)
- Customizable templates and naming conventions
- Built-in unit tests for generated code
- SQLite-specific optimizations

## Code Generation

The `GenerationService` class in `src/DotNet.SQLite.CrudGenerator/Services/GenerationService.cs` is responsible for generating CRUD operations, database migrations, and gRPC service definitions from C# model classes.

### Purpose

The service provides methods to generate:
- Repository interfaces (`IEntityRepository`)
- Repository implementations (`EntityRepository`)
- Database migration scripts (SQL)
- gRPC service definitions (proto files)

It supports both single-column primary keys (conventional `Id` property) and composite primary keys (via `CompositeKeyAttribute`).

### CLI Usage

The generator can be used via the command-line interface (CLI) provided by the application.

Example:
  dotnet run -- --entity MyApp.Models.Product --output ./Generated --soft-delete

Options:
  --entity      Required. The full name of the entity type (including namespace) to generate code for.
  --output      Optional. Output directory for generated files. Defaults to "./Generated".
  --soft-delete Optional. Enable soft-delete generation (adds IsDeleted column and adjusts queries).

Note: The CLI is defined in `src/DotNet.SQLite.CrudGenerator/Program.cs`.

## Type mapping

The generator maps C# property types to SQLite column types, used when generating migrations. It never creates entity classes from a database file, and `SchemaReader` only reads table names and column declared types.

`TypeMapper` (`src/DotNet.SQLite.CrudGenerator/Utilities/TypeMapper.cs`) maps the other way, from a SQLite declared type to a C# type name. It has built-in mappings for `INTEGER`, `REAL`, `TEXT` and `BLOB`, which `TypeMapperOptions.CustomMappings` can override. Any other declared type gets `TypeMapperOptions.FallbackType`, which must be set. The options are validated when the mapper is constructed, and an `OptionsValidationException` lists every invalid entry. The generator does not use `TypeMapper` yet.

The migration DDL is produced by `GenerationService` (`GenerateColumnDefinitions` and `GetNullableColumnDefinition` in `src/DotNet.SQLite.CrudGenerator/Services/GenerationService.cs`). The table below reflects that code.

| C# property type | SQLite column (not nullable) | SQLite column (nullable: `T?`, or reference type without `[Required]`) |
|------------------|------------------------------|------------------------------------------------------------------------|
| `int`            | `INTEGER NOT NULL`           | `INTEGER`                                                              |
| `bool`           | `INTEGER NOT NULL`           | `INTEGER`                                                              |
| `decimal`        | `REAL NOT NULL`              | `REAL`                                                                 |
| `string`         | `TEXT NOT NULL` (with `[Required]`) | `TEXT`                                                          |
| `DateTime`       | `TEXT NOT NULL`              | `TEXT`                                                                 |
| `long`, `short`, `byte`, `double`, `float`, `Guid`, `byte[]`, other types | `TEXT NOT NULL` | `TEXT` |

Special cases:
- The `Id` property is always `INTEGER PRIMARY KEY AUTOINCREMENT`, whatever its type.
- Properties named `CreatedAt` or `UpdatedAt` are always `TEXT NOT NULL`, whatever their type.
- Composite key columns (`[CompositeKey]`) are always `NOT NULL`: `INTEGER` for `int`/`long`, otherwise `TEXT`.
- `long` is not in the DDL switch, so it falls through to `TEXT`, and `long?` also becomes `TEXT`. Use `int` for integer keys and counters.

### Nullability

- A nullable value type (`int?`, `decimal?`, `bool?`, `DateTime?`) produces a column without `NOT NULL`.
- A non-nullable value type (`int`, `decimal`, `bool`, ...) produces `NOT NULL`.
- A reference type (`string`, `byte[]`) produces a nullable column unless it has `[Required]`. `string?` and `string` without `[Required]` both produce `TEXT`.

Nullable reference annotations (`string?`) affect only the generated C# types. The generator decides `NOT NULL` from `[Required]` and the value-type rule above, not from `?`.

### Example

```csharp
using System.ComponentModel.DataAnnotations;

public class Invoice
{
    public int Id { get; set; }                                     // Id INTEGER PRIMARY KEY AUTOINCREMENT
    [Required] public string Number { get; set; } = string.Empty;  // Number TEXT NOT NULL
    public string? Note { get; set; }                               // Note TEXT
    public int Quantity { get; set; }                               // Quantity INTEGER NOT NULL
    public int? Discount { get; set; }                              // Discount INTEGER
    public decimal Total { get; set; }                              // Total REAL NOT NULL
}
```

### Overriding or extending a mapping

Not supported. The mapping is private to `GenerationService`, and there is no attribute, option, or public extension point to change a column type. To store a different type, either change the C# property type to one that is mapped the way you need, or edit the generated migration SQL by hand before applying it. Regenerating the migration overwrites hand edits.

### Known mismatch with `diff`

`MigrationDiffService` (used by the `diff` command) has its own C# to SQLite mapping. For `long`, `short`, `byte`, `float`, `double` and their nullable forms, it expects `INTEGER` or `REAL`, but the migration creates `TEXT`. `diff` therefore reports a type mismatch for these columns even when the database matches the migration.

## Query Builder Generation

`QueryBuilderGenerationService` in `src/DotNet.SQLite.CrudGenerator/Services/QueryBuilderGenerationService.cs` generates a strongly-typed, fluent SQL SELECT builder for an entity type. It wraps raw SQL construction in a readable API so callers can compose filters, sorting, and pagination without hand-writing query strings.

For an entity `Product`, the generated `ProductQueryBuilder` (namespace `DotNet.SQLite.CrudGenerator.Generated`):
- Targets the table `Products` (entity name plus `s`).
- Exposes `Select`, `Where`, `WhereNull`, `WhereNotNull`, `OrderBy`, `OrderByDescending`, `Limit`, `Offset`, `Reset`, and `Build`.
- Adds one `Where<PropertyName>(op, value)` convenience method per readable property, with the C# type mapped to a friendly type name (`string?` for strings, `int?`/`DateTime?` for nullable values, and so on).
- Returns `Build()` as a `(Sql, Parameters)` tuple, where values are bound as `@pN` parameters rather than interpolated.

Usage:

```csharp
var service = new QueryBuilderGenerationService("./Generated");

// Writes ./Generated/ProductQueryBuilder.cs and returns its path
string path = await service.GenerateQueryBuilderAsync(typeof(Product));

// Or get the source text without writing it (useful for previews and tests)
string source = service.BuildQueryBuilderSource(typeof(Product));
```

Generated builder call chain:

```csharp
var (sql, parameters) = new ProductQueryBuilder()
    .WherePrice(">", 10m)
    .WhereNotNull("Category")
    .OrderByDescending("Price")
    .Limit(20)
    .Offset(40)
    .Build();
```

Notes:
- Only values are parameterised. Column names and SQL operators passed to `Where`, `OrderBy`, and `Select` are inserted as-is, so they must come from trusted code, not user input.
- `Limit` and `Offset` reject negative values with `ArgumentOutOfRangeException`.

## Data Export

The `DataExportService` class in `src/DotNet.SQLite.CrudGenerator/Services/DataExportService.cs` exports entity collections to a variety of text formats. It is a thin facade over the formatters in `src/DotNet.SQLite.CrudGenerator/Formatters` and supports streaming output to files and streams.

### Supported Formats

- **CSV** — Comma-separated values, one row per entity with a header row of property names.
- **JSON** — Pretty-printed JSON array of entities.
- **XML** — XML document representing the entity collection.
- **JSON Lines** — One JSON object per line, suitable for streaming large datasets.
- **Markdown** — A GitHub-flavored Markdown table with a header row, a separator row, and one row per entity. Pipe characters in cell values are escaped.

### Methods

- `ExportAsJsonAsync<T>` / `ExportAsCsvAsync<T>` / `ExportAsXmlAsync<T>` — Return the serialized data as a string.
- `ExportAsJsonLinesAsync<T>` — Return the data as a JSON Lines string.
- `ExportAsJsonLinesToFileAsync<T>` / `ExportAsMarkdownToFileAsync<T>` — Write the data to a file, creating the parent directory if needed.
- `ExportAsJsonLinesToStreamAsync<T>` — Write JSON Lines to a stream.
- `ExportAsMarkdownAsync<T>` — Return the data as a Markdown table string.
- `ExportToFileAsync<T>` / `ExportToStreamAsync<T>` — Write the data in a given `ExportFormat` (`Json`, `Csv`, or `Xml`) to a file or stream.
- `GenerateExportReport<T>` — Produce an `ExportReport` describing the export (entity name, item count, timestamp, and available formats).

### Usage Example

Here's an example demonstrating how to export a collection of `Product` entities as a Markdown table:

```csharp
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public class DataExportExample
{
    public static async Task Main()
    {
        var products = new List<Product>
        {
            new Product { Id = 1, Name = "Widget", Price = 19.99m },
            new Product { Id = 2, Name = "Gadget", Price = 29.99m }
        };

        var exportService = new DataExportService();

        string csv = await exportService.ExportAsCsvAsync(products);
        string json = await exportService.ExportAsJsonAsync(products);
        string xml = await exportService.ExportAsXmlAsync(products);
        string markdown = await exportService.ExportAsMarkdownAsync(products);

        Console.WriteLine(markdown);

        await exportService.ExportAsMarkdownToFileAsync(products, "./exports/products.md");
    }
}
```

## CLI Commands

Command-line arguments are parsed by `CommandParser` in
`src/DotNet.SQLite.CrudGenerator/CLI/CommandParser.cs`. The parser registers
commands via `RegisterCommand<T>(name)`, then `ParseAndExecuteAsync` dispatches
the first argument to the matching `ICommand` implementation, passing the
remaining arguments through. Unknown commands trigger a Levenshtein-based
suggestion and a non-zero exit code. Global flags `-h`/`--help`/`help` print
usage, and `-v`/`--version`/`version` print the assembly version.

Available commands:

- `generate` — Generate CRUD operations, migrations, and gRPC services.
- `list` — List all available models for generation.
- `validate` — Validate model definitions.
- `diff` — Compare entity models against the live database schema.
- `migrate` — Execute database migrations.
- `stats` — Show database statistics.

Example:

  dotnet run generate --model User --output ./Generated
  dotnet run migrate --direction up
  dotnet run diff --verbose

## Usage

See [USAGE.md](USAGE.md) for detailed instructions.

## Test Documentation


### MigrationDiffServiceTests

`MigrationDiffServiceTests` is a test class that contains unit tests for `MigrationDiffService`. It provides various test methods to verify the correctness of database schema generation, diff computation, and actual schema retrieval against an in-memory SQLite database.

Here's an example of using `MigrationDiffServiceTests` in a test class:

```csharp
using DotNet.SQLite.CrudGenerator.Tests;

public class MigrationDiffServiceTestsExample : IDisposable
{
    private readonly MigrationDiffServiceTests _test;

    public MigrationDiffServiceTestsExample()
    {
        _test = new MigrationDiffServiceTests();
    }

    public void Dispose()
    {
        _test.Dispose();
    }

    [Fact]
    public void TestGetExpectedSchema_ReturnsCorrectColumnTypes()
    {
        // Arrange
        // Act
        var schema = _test.GetExpectedSchema(typeof(_test.SimpleEntity));

        // Assert
        // assertions...
    }
}
```

### UserServiceTests

`UserServiceTests` is a test class that verifies the behavior of **UserService** by using a mocked `IRepository<User, int>`. It contains async test methods that cover the most common service operations: retrieving a user by id (both existing and non‑existent), fetching all users, creating a new user, updating an existing user, and deleting a user.

```csharp
using System.Threading.Tasks;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using DotNet.SQLite.CrudGenerator.Interfaces;
using NSubstitute;

public class UserServiceTestsExample
{
    public static async Task Main()
    {
        var tests = new UserServiceTests();

        await tests.GetAsync_WithValidId_ReturnsUserFromRepository();
        await tests.GetAsync_WithNonExistentId_ReturnsNull();
        await tests.GetAllAsync_ReturnsAllUsersFromRepository();
        await tests.CreateAsync_AddsUserThroughRepository();
        await tests.UpdateAsync_UpdatesUserThroughRepository();
        await tests.DeleteAsync_DeletesUserThroughRepository();
    }
}
```

### GenerationServiceTests

`GenerationServiceTests` is a test class that contains unit tests for the `GenerationService`.
It demonstrates how to instantiate the test class, run a test method, and clean up resources. The example below shows a simple usage pattern that compiles and runs the test methods.

```csharp
using DotNet.SQLite.CrudGenerator.Tests;
using System.Threading.Tasks;

public class GenerationServiceTestsExample
{
    public static async Task Main()
    {
        var tests = new GenerationServiceTests();
        await tests.GenerateRepositoryInterfaceAsync_GeneratesCorrectInterfaceFile();
        await tests.GenerateMigrationAsync_GeneratesCorrectSqlMigrationFile();
        await tests.GenerateGrpcServiceAsync_GeneratesCorrectProtoFile();
        tests.Dispose();
    }
}
```

### EventBusValidation

`EventBusValidation` is a static utility class that provides validation helpers for domain events and event bus related types. It offers methods to validate `DomainEvent`, `EventEnvelope`, and `EventBusStatistics` instances, ensuring consistent error handling when event validation fails.

The class provides three main patterns for each validation scenario:
- `Validate()` methods that return a list of validation problems
- `IsValid()` methods that return a boolean indicating validity  
- `EnsureValid()` methods that throw exceptions when validation fails

Here's a realistic example demonstrating how to use `EventBusValidation` in an event publishing scenario:

```csharp
using DotNet.SQLite.CrudGenerator.Events;
using System;

public class EventBusExample
{
    public static void Main()
    {
        // Create a valid domain event
        var validEvent = new DomainEvent(
            aggregateId: Guid.NewGuid(),
            eventName: "UserCreated",
            occurredAt: DateTime.UtcNow,
            data: new { UserId = 42, Username = "john_doe" }
        );

        // Validate using IsValid() pattern
        if (validEvent.IsValid())
        {
            Console.WriteLine("Domain event is valid");
        }
        else
        {
            var problems = validEvent.Validate();
            Console.WriteLine($"Validation failed: {string.Join(", ", problems)}");
        }

        // Validate using Validate() pattern
        var envelope = new EventEnvelope(
            eventId: Guid.NewGuid(),
            eventTypeName: "UserCreated",
            timestamp: DateTime.UtcNow,
            data: validEvent
        );

        var envelopeProblems = envelope.Validate();
        if (envelopeProblems.Count > 0)
        {
            Console.WriteLine("Event envelope validation errors:");
            foreach (var problem in envelopeProblems)
            {
                Console.WriteLine($"- {problem}");
            }
        }

        // Validate using EnsureValid() pattern for immediate failure
        try
        {
            var invalidEvent = new DomainEvent(
                aggregateId: Guid.Empty, // Invalid: empty GUID
                eventName: "", // Invalid: empty name
                occurredAt: DateTime.MinValue, // Invalid: default DateTime
                data: null
            );
            
            invalidEvent.EnsureValid(); // This will throw
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"Validation failed as expected: {ex.Message}");
        }

        // Create valid statistics
        var stats = new EventBusStatistics
        {
            RegisteredEventTypes = 15,
            TotalSubscriptions = 42,
            TotalEventsPublished = 1000,
            Subscriptions = new Dictionary<string, int>
            {
                { "UserCreated", 10 },
                { "OrderPlaced", 15 },
                { "PaymentProcessed", 17 }
            }
        };

        // Validate statistics
        if (stats.IsValid())
        {
            Console.WriteLine("Event bus statistics are valid");
            Console.WriteLine($"Total events published: {stats.TotalEventsPublished}");
        }
    }
}
```

### EntityChangedEventValidation

`EntityChangedEventValidation` is a static utility class that provides validation helpers for entity change events. It offers methods to validate `EntityChangedEvent<T>`, `EntityCreatedEvent<T>`, `EntityUpdatedEvent<T>`, `EntityDeletedEvent<T>`, `BulkEntityChangedEvent<T>`, `ProductRestockedEvent`, and `ProductSoldEvent` instances, ensuring consistent error handling when event validation fails.

The class provides three main patterns for each validation scenario:
- `Validate()` methods that return a list of validation problems
- `IsValid()` methods that return a boolean indicating validity  
- `EnsureValid()` methods that throw exceptions when validation fails

Here's a realistic example demonstrating how to use `EntityChangedEventValidation` in an event handling scenario:

```csharp
using DotNet.SQLite.CrudGenerator.Events;
using System;
using System.Collections.Generic;

public class EntityEventExample
{
    public static void Main()
    {
        // Create a valid entity created event
        var product = new Product { Id = 1, Name = "Widget", Price = 19.99m };
        var createdEvent = new EntityCreatedEvent<Product>
        {
            Entity = product,
            EntityType = "Product",
            AggregateId = Guid.NewGuid(),
            OccurredAt = DateTime.UtcNow,
            EventName = "ProductCreated"
        };

        // Validate using IsValid() pattern
        if (createdEvent.IsValid())
        {
            Console.WriteLine("EntityCreatedEvent is valid");
        }
        else
        {
            var problems = createdEvent.Validate();
            Console.WriteLine($"Validation failed: {string.Join(", ", problems)}");
        }

        // Validate using Validate() pattern with detailed feedback
        var updatedEvent = new EntityUpdatedEvent<Product>
        {
            Entity = product,
            OldEntity = new Product { Id = 1, Name = "Widget", Price = 15.99m },
            EntityType = "Product",
            AggregateId = Guid.Empty, // Invalid: empty GUID
            OccurredAt = DateTime.UtcNow.AddDays(-366), // Invalid: too old
            EventName = "ProductUpdated",
            Changes = new Dictionary<string, object>
            {
                { "Price", 19.99m },
                { "Name", "Widget" }
            }
        };

        var problems = updatedEvent.Validate();
        if (problems.Count > 0)
        {
            Console.WriteLine("EntityUpdatedEvent validation errors:");
            foreach (var problem in problems)
            {
                Console.WriteLine($"- {problem}");
            }
        }

        // Validate using EnsureValid() pattern for immediate failure
        try
        {
            var invalidEvent = new EntityCreatedEvent<Product>
            {
                Entity = null, // Invalid: null entity
                EntityType = "", // Invalid: empty type
                AggregateId = Guid.Empty, // Invalid: empty GUID
                OccurredAt = DateTime.MinValue, // Invalid: default DateTime
                EventName = new string('x', 201) // Invalid: too long
            };

            invalidEvent.EnsureValid(); // This will throw
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"Validation failed as expected:{Environment.NewLine}{ex.Message}");
        }

        // Create a bulk entity changed event
        var bulkEvent = new BulkEntityChangedEvent<Product>
        {
            Count = 3,
            Operation = "UpdateInventory",
            Entities = new List<Product?>
            {
                new Product { Id = 1, Name = "Widget" },
                new Product { Id = 2, Name = "Gadget" },
                new Product { Id = 3, Name = "Gizmo" }
            },
            AggregateId = Guid.NewGuid(),
            OccurredAt = DateTime.UtcNow,
            EventName = "BulkProductUpdate"
        };

        // Validate bulk event
        if (bulkEvent.IsValid())
        {
            Console.WriteLine("BulkEntityChangedEvent is valid");
            Console.WriteLine($"Processing {bulkEvent.Count} entities");
        }

        // Validate domain-specific events
        var restockedEvent = new ProductRestockedEvent
        {
            ProductId = 42,
            QuantityAdded = 100,
            NewQuantity = 150,
            AggregateId = Guid.NewGuid(),
            OccurredAt = DateTime.UtcNow,
            EventName = "InventoryRestocked"
        };

        if (restockedEvent.IsValid())
        {
            Console.WriteLine($"Product {restockedEvent.ProductId} restocked: +{restockedEvent.QuantityAdded}");
        }
    }
}

// Example entity class
public class Product
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public decimal Price { get; set; }
}
```

### DependencyInjectionJsonExtensions

`DependencyInjectionJsonExtensions` is a static utility class that provides System.Text.Json serialization extensions for dependency injection configuration. It enables converting `DatabaseSettings` and `DotnetSqliteCrudGeneratorOptions` objects to/from JSON format with camelCase property naming and null value handling.

The extension methods support both regular deserialization and safe try-pattern deserialization, making it easy to work with configuration in JSON format for dependency injection setup.

Here's a realistic example demonstrating how to use `DependencyInjectionJsonExtensions` for serializing and deserializing configuration:

```csharp
using DotNet.SQLite.CrudGenerator.Configuration;
using System;

public class DependencyInjectionConfigExample
{
    public static void Main()
    {
        // Create database settings
        var dbSettings = new DatabaseSettings
        {
            FilePath = @"/var/data/myapp.db",
            ConnectionString = "Data Source=/var/data/myapp.db;Version=3;",
            EnableLogging = true,
            ConnectionTimeout = 30,
            AutoCreateDatabase = true
        };

        // Serialize to JSON (compact format)
        string json = dbSettings.ToJson();
        Console.WriteLine("Serialized database settings:");
        Console.WriteLine(json);
        
        // Serialize to indented JSON (readable format)
        string indentedJson = dbSettings.ToJson(indented: true);
        Console.WriteLine("\nIndented JSON:");
        Console.WriteLine(indentedJson);

        // Deserialize from JSON
        var deserializedSettings = DependencyInjectionJsonExtensions.FromJsonToDatabaseSettings(json);
        Console.WriteLine($"\nDeserialized settings - FilePath: {deserializedSettings?.FilePath}");

        // Safe deserialization using try-pattern
        string invalidJson = "{ invalid json";
        bool success = DependencyInjectionJsonExtensions.TryFromJsonToDatabaseSettings(invalidJson, out var result);
        Console.WriteLine($"\nSafe deserialization of invalid JSON: {(success ? "Success" : "Failed (as expected)")}");

        // Create generator options
        var options = new DotnetSqliteCrudGeneratorOptions
        {
            Namespace = "MyApp.Data",
            GenerateMigrations = true,
            GenerateServices = true,
            GenerateGrpc = false,
            ConnectionTimeout = 60,
            EnableLogging = true
        };

        // Serialize options to JSON
        string optionsJson = options.ToJson();
        Console.WriteLine("\nSerialized generator options:");
        Console.WriteLine(optionsJson);

        // Deserialize options from JSON
        var deserializedOptions = DependencyInjectionJsonExtensions.FromJsonToOptions(optionsJson);
        Console.WriteLine($"\nDeserialized options - Namespace: {deserializedOptions?.Namespace}");

        // Example with connection pool configuration
        var poolConfig = new ConnectionPoolConfiguration
        {
            MinPoolSize = 5,
            MaxPoolSize = 100,
            IdleTimeoutMs = 300000,
            AcquireTimeoutMs = 30000,
            CleanupIntervalMs = 60000,
            EnableDiagnostics = true
        };

        string poolJson = poolConfig.ToJson();
        Console.WriteLine("\nSerialized connection pool configuration:");
        Console.WriteLine(poolJson);
    }
}
```

### NamingConventionHelperJsonExtensions

`NamingConventionHelperJsonExtensions` is a static utility class that provides System.Text.Json serialization and deserialization extensions for naming convention data structures. It enables converting `NamingConventionInfo` and `PropertyConventionInfo` objects to/from JSON format with camelCase property naming and null value handling.

The extension methods support both regular deserialization and safe try-pattern deserialization, making it easy to work with naming convention configurations in JSON format.

Here's a realistic example demonstrating how to use `NamingConventionHelperJsonExtensions` for serializing and deserializing naming conventions:

```csharp
using DotNet.SQLite.CrudGenerator.Utilities;
using System;

public class NamingConventionExample
{
    public static void Main()
    {
        // Create a naming convention info for entity naming
        var entityConvention = new NamingConventionInfo
        {
            EntityPrefix = "tbl",
            EntitySuffix = "Entity",
            UsePascalCase = true,
            PluralizeEntityNames = true,
            IncludeSchemaPrefix = false
        };

        // Serialize to JSON (compact format)
        string entityJson = entityConvention.ToJson();
        Console.WriteLine("Serialized entity naming convention:");
        Console.WriteLine(entityJson);

        // Serialize to indented JSON (readable format)
        string indentedEntityJson = entityConvention.ToJson(indented: true);
        Console.WriteLine("\nIndented entity naming convention JSON:");
        Console.WriteLine(indentedEntityJson);

        // Deserialize from JSON
        var deserializedConvention = NamingConventionHelperJsonExtensions.FromJsonToNamingConventionInfo(entityJson);
        Console.WriteLine($"\nDeserialized convention - EntityPrefix: {deserializedConvention?.EntityPrefix}");

        // Create a property naming convention
        var propertyConvention = new PropertyConventionInfo
        {
            PropertyPrefix = "prop",
            PropertySuffix = "Field",
            UseCamelCase = true,
            IncludeTypeInName = true,
            UseUnderscoreSeparators = false
        };

        // Serialize property convention to JSON
        string propertyJson = propertyConvention.ToJson();
        Console.WriteLine("\nSerialized property naming convention:");
        Console.WriteLine(propertyJson);

        // Deserialize property convention from JSON
        var deserializedPropertyConvention = NamingConventionHelperJsonExtensions.FromJsonToPropertyConventionInfo(propertyJson);
        Console.WriteLine($"\nDeserialized property convention - PropertyPrefix: {deserializedPropertyConvention?.PropertyPrefix}");

        // Safe deserialization using try-pattern for entity convention
        string invalidEntityJson = "{ invalid json";
        bool entitySuccess = NamingConventionHelperJsonExtensions.TryFromJson(invalidEntityJson, out var entityResult);
        Console.WriteLine($"\nSafe deserialization of invalid entity JSON: {(entitySuccess ? "Success" : "Failed (as expected)")}");

        // Safe deserialization using try-pattern for property convention
        bool propertySuccess = NamingConventionHelperJsonExtensions.TryFromJson(invalidEntityJson, out var propertyResult);
        Console.WriteLine($"Safe deserialization of invalid property JSON: {(propertySuccess ? "Success" : "Failed (as expected)")}");
    }
}
```

### PerformanceMonitorJsonExtensions

`PerformanceMonitorJsonExtensions` is a static utility class that provides System.Text.Json serialization and deserialization extensions for performance monitoring data structures. It enables converting `PerformanceMonitor`, `OperationMetrics`, `PerformanceReport`, and `MemoryInfo` objects to/from JSON format with camelCase property naming, null value handling, and cycle reference prevention.

The extension methods support both regular deserialization and safe try-pattern deserialization, making it easy to work with performance monitoring configurations and metrics in JSON format.

Here's a realistic example demonstrating how to use `PerformanceMonitorJsonExtensions` for serializing and deserializing performance monitoring data:

```csharp
using DotNet.SQLite.CrudGenerator.Utilities;
using System;
using System.Collections.Generic;

public class PerformanceMonitoringExample
{
    public static void Main()
    {
        // Create a performance monitor instance with operation metrics
        var performanceMonitor = new PerformanceMonitor
        {
            MonitorId = Guid.NewGuid(),
            StartTime = DateTime.UtcNow.AddMinutes(-5),
            EndTime = DateTime.UtcNow,
            IsCompleted = true,
            Operations = new List<OperationMetrics>
            {
                new OperationMetrics
                {
                    OperationName = "DatabaseQuery",
                    DurationMs = 125,
                    SuccessCount = 100,
                    FailureCount = 2,
                    AverageDurationMs = 125.5,
                    MaxDurationMs = 250,
                    MinDurationMs = 50
                },
                new OperationMetrics
                {
                    OperationName = "CacheLookup",
                    DurationMs = 2,
                    SuccessCount = 500,
                    FailureCount = 0,
                    AverageDurationMs = 1.8,
                    MaxDurationMs = 15,
                    MinDurationMs = 1
                }
            },
            MemoryUsage = new MemoryInfo
            {
                TotalMemoryBytes = 1024 * 1024 * 1024, // 1GB
                UsedMemoryBytes = 512 * 1024 * 1024,   // 512MB
                FreeMemoryBytes = 512 * 1024 * 1024,   // 512MB
                ProcessMemoryBytes = 256 * 1024 * 1024, // 256MB
                PeakMemoryBytes = 768 * 1024 * 1024     // 768MB
            }
        };

        // Serialize to JSON (compact format)
        string json = performanceMonitor.ToJson();
        Console.WriteLine("Serialized performance monitor:");
        Console.WriteLine(json);

        // Serialize to indented JSON (readable format)
        string indentedJson = performanceMonitor.ToJson(indented: true);
        Console.WriteLine("\nIndented performance monitor JSON:");
        Console.WriteLine(indentedJson);

        // Deserialize from JSON
        var deserializedMonitor = PerformanceMonitorJsonExtensions.FromJson(json);
        Console.WriteLine($"\nDeserialized monitor - MonitorId: {deserializedMonitor?.MonitorId}");
        Console.WriteLine($"Operations count: {deserializedMonitor?.Operations?.Count}");
        Console.WriteLine($"Memory usage - Total: {deserializedMonitor?.MemoryUsage?.TotalMemoryBytes} bytes");

        // Safe deserialization using try-pattern
        string invalidJson = "{ invalid json";
        bool success = PerformanceMonitorJsonExtensions.TryFromJsonToPerformanceMonitor(invalidJson, out var result);
        Console.WriteLine($"\nSafe deserialization of invalid JSON: {(success ? "Success" : "Failed (as expected)")}");

        // Serialize individual operation metrics
        var operationMetrics = new OperationMetrics
        {
            OperationName = "APIRequest",
            DurationMs = 85,
            SuccessCount = 200,
            FailureCount = 5,
            AverageDurationMs = 87.2,
            MaxDurationMs = 150,
            MinDurationMs = 45
        };

        string operationJson = operationMetrics.ToJson();
        Console.WriteLine("\nSerialized operation metrics:");
        Console.WriteLine(operationJson);

        // Deserialize operation metrics
        var deserializedOperation = PerformanceMonitorJsonExtensions.FromJsonToOperationMetrics(operationJson);
        Console.WriteLine($"\nDeserialized operation - Name: {deserializedOperation?.OperationName}, Duration: {deserializedOperation?.DurationMs}ms");

        // Serialize memory info
        var memoryInfo = new MemoryInfo
        {
            TotalMemoryBytes = 2147483648, // 2GB
            UsedMemoryBytes = 1073741824,   // 1GB
            FreeMemoryBytes = 1073741824,   // 1GB
            ProcessMemoryBytes = 536870912,  // 512MB
            PeakMemoryBytes = 1610612736     // 1.5GB
        };

        string memoryJson = memoryInfo.ToJson();
        Console.WriteLine("\nSerialized memory info:");
        Console.WriteLine(memoryJson);

        // Deserialize memory info
        var deserializedMemory = PerformanceMonitorJsonExtensions.FromJsonToMemoryInfo(memoryJson);
        Console.WriteLine($"\nDeserialized memory - Total: {deserializedMemory?.TotalMemoryBytes} bytes, Used: {deserializedMemory?.UsedMemoryBytes} bytes");
    }
}
```

### OrderValidation

`OrderValidation` is a static utility class that provides comprehensive validation helpers for the `Order` entity. It offers methods to validate order state, final total calculations, and business rules for shipping and cancellation operations, ensuring consistent error handling throughout the order lifecycle.

The class provides three main patterns for each validation scenario:
- `Validate*()` methods that return a list of validation problems
- `IsValid*()` methods that return a boolean indicating validity
- `Ensure*Valid()` methods that throw exceptions when validation fails

Here's a realistic example demonstrating how to use `OrderValidation` in an order processing scenario:

```csharp
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Enums;
using System;

public class OrderProcessingExample
{
    public static void Main()
    {
        // Create a valid order
        var order = new Order
        {
            UserId = 42,
            OrderNumber = "ORD-2024-00123",
            Status = EntityStatus.Pending,
            TotalAmount = 199.99m,
            TaxAmount = 19.99m,
            DiscountAmount = 5.00m,
            ItemCount = 3,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            UpdatedAt = DateTime.UtcNow.AddMinutes(-5),
            ShippingAddress = "123 Main St, Anytown, USA 12345",
            BillingAddress = "123 Main St, Anytown, USA 12345",
            Notes = "Express delivery"
        };

        // Validate complete order state
        if (order.IsValid())
        {
            Console.WriteLine("Order is valid and ready for processing");
        }
        else
        {
            var problems = order.ValidateAll();
            Console.WriteLine("Order validation errors:");
            foreach (var problem in problems)
            {
                Console.WriteLine($"- {problem}");
            }
        }

        // Validate final total calculation
        if (order.IsFinalTotalValid())
        {
            Console.WriteLine($"Final total is correct: {order.CalculateFinalTotal():C}");
        }
        else
        {
            var errors = order.ValidateFinalTotal();
            Console.WriteLine("Final total validation errors:");
            foreach (var error in errors)
            {
                Console.WriteLine($"- {error}");
            }
        }

        // Check if order can be shipped using validation pattern
        if (order.CanShip())
        {
            Console.WriteLine("Order can be shipped");
        }
        else
        {
            var errors = order.ValidateCanShip();
            Console.WriteLine("Order cannot be shipped:");
            foreach (var error in errors)
            {
                Console.WriteLine($"- {error}");
            }
        }

        // Check if order can be cancelled using validation pattern
        if (order.CanCancel())
        {
            Console.WriteLine("Order can be cancelled");
        }
        else
        {
            var errors = order.ValidateCanCancel();
            Console.WriteLine("Order cannot be cancelled:");
            foreach (var error in errors)
            {
                Console.WriteLine($"- {error}");
            }
        }

        // Use EnsureValid pattern for immediate failure
        try
        {
            var invalidOrder = new Order
            {
                UserId = 0, // Invalid: zero user ID
                OrderNumber = "", // Invalid: empty order number
                Status = EntityStatus.Pending,
                TotalAmount = -100, // Invalid: negative amount
                TaxAmount = 0,
                DiscountAmount = 0,
                ItemCount = 0, // Invalid: zero items
                CreatedAt = DateTime.UtcNow.AddDays(-1),
                UpdatedAt = DateTime.UtcNow.AddDays(-2), // Invalid: updated before created
                ShippingAddress = "", // Invalid: empty shipping address
                BillingAddress = "", // Invalid: empty billing address
                Notes = new string('x', 600) // Invalid: too long
            };

            invalidOrder.EnsureValid(); // This will throw
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"Order validation failed as expected:{Environment.NewLine}{ex.Message}");
        }

        // Use EnsureCanShip pattern for immediate shipping validation
        try
        {
            var nonPendingOrder = new Order
            {
                UserId = 1,
                OrderNumber = "ORD-123",
                Status = EntityStatus.Shipped, // Invalid: already shipped
                TotalAmount = 100,
                ItemCount = 1,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                ShippingAddress = "123 Main St"
            };

            nonPendingOrder.EnsureCanShip(); // This will throw
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"Shipping validation failed as expected:{Environment.NewLine}{ex.Message}");
        }
    }
}
```

## CachingIntegrationTests

`CachingIntegrationTests` is a test class that contains integration tests for the `MemoryCacheProvider` caching implementation. It verifies that the cache provider correctly stores, retrieves, expires, and manages items according to the configured eviction policy and TTL settings.

Here's an example of using `CachingIntegrationTests` to demonstrate the cache provider's functionality:

```csharp
using DotNet.SQLite.CrudGenerator.Caching;
using DotNet.SQLite.CrudGenerator.Configuration;
using System;
using System.Threading.Tasks;

public class CacheProviderExample : IDisposable
{
    private MemoryCacheProvider _cacheProvider;
    private CacheConfiguration _cacheConfiguration;

    public CacheProviderExample()
    {
        _cacheConfiguration = new CacheConfiguration
        {
            Enabled = true,
            MaxSizeBytes = 1024 * 10, // 10 KB for testing
            DefaultTTL = TimeSpan.FromMinutes(1)
        };
        _cacheProvider = new MemoryCacheProvider(_cacheConfiguration.MaxSizeBytes);
    }

    public void Dispose()
    {
        _cacheProvider.ClearAsync().GetAwaiter().GetResult();
    }

    public async Task ExampleUsage()
    {
        // Set a value in cache
        await _cacheProvider.SetAsync("user:123", "John Doe");
        
        // Check if value exists
        var exists = await _cacheProvider.ExistsAsync("user:123");
        Console.WriteLine($"User exists: {exists}"); // Output: User exists: True
        
        // Get value from cache
        var userName = await _cacheProvider.GetAsync<string>("user:123");
        Console.WriteLine($"User name: {userName}"); // Output: User name: John Doe
        
        // Get or set with factory pattern
        var productName = await _cacheProvider.GetOrSetAsync(
            "product:456",
            async () => await FetchProductFromDatabaseAsync(456)
        );
        
        // Remove item from cache
        await _cacheProvider.RemoveAsync("user:123");
        
        // Clear entire cache
        await _cacheProvider.ClearAsync();
        
        // Get cache statistics
        var stats = _cacheProvider.GetStatistics();
        Console.WriteLine($"Total items: {stats.TotalItems}");
        Console.WriteLine($"Total size: {stats.TotalSizeBytes} bytes");
    }

    private async Task<string> FetchProductFromDatabaseAsync(int id)
    {
        // Simulate database fetch
        await Task.Delay(100);
        return $"Product {id}";
    }
}
```

### StringExtensionsTests

`StringExtensionsTests` is a test class that contains unit tests for the `StringExtensions` utility class, verifying various string manipulation and formatting operations such as PascalCase conversion, camelCase conversion, pluralization, truncation, slug generation, and snake_case conversion.

Here's an example demonstrating how to use the `StringExtensions` methods based on the actual test cases:



```csharp
using DotNet.SQLite.CrudGenerator.Utilities;

public class StringExtensionsExample
{
    public static void Main()
    {
        // PascalCase conversion
        var pascalResult = "user_profile_id".ToPascalCase();
        Console.WriteLine(pascalResult); // Output: UserProfileId
        
        // camelCase conversion
        var camelResult = "first_name".ToCamelCase();
        Console.WriteLine(camelResult); // Output: firstName
        
        // Pluralization
        var pluralResult = "category".Pluralize();
        Console.WriteLine(pluralResult); // Output: categories
        
        // Truncation with ellipsis
        var truncatedResult = "This is a long product description".Truncate(20, addEllipsis: true);
        Console.WriteLine(truncatedResult); // Output: This is a long produ...
        
        // Slug generation
        var slugResult = "My Product Name 2024".ToSlug();
        Console.WriteLine(slugResult); // Output: my-product-name-2024
        
        // snake_case conversion
        var snakeResult = "StockQuantity".ToSnakeCase();
        Console.WriteLine(snakeResult); // Output: stock_quantity
        
        // Null/empty handling
        var nullResult = ((string?)null).ToPascalCase();
        Console.WriteLine(nullResult); // Output: (null)
        
        var emptyResult = "".ToSnakeCase();
        Console.WriteLine(emptyResult); // Output: (empty string)
    }
}
```

### AuditTrailServiceTests

`AuditTrailServiceTests` is a test class that contains unit tests for the `AuditTrailService` class. It verifies that audit trail entries are correctly persisted, queried, and managed in the database. The test class demonstrates various scenarios including recording operations, querying by filters, entity-specific trails, and summary statistics.


Here's an example of using `AuditTrailServiceTests` to demonstrate audit trail functionality:

```csharp
using System;
using System.Threading.Tasks;
using DotNet.SQLite.CrudGenerator.Tests;
using DotNet.SQLite.CrudGenerator.Enums;

public class AuditTrailExample : IDisposable
{
    private readonly AuditTrailServiceTests _test;

    public AuditTrailExample()
    {
        _test = new AuditTrailServiceTests();
    }

    public void Dispose()
    {
        _test.Dispose();
    }

    public async Task ExampleUsage()
    {
        // Record a create operation
        await _test._sut.RecordAsync("Product", 1, OperationType.Create, 42, 
            newValues: "{\"Name\":\"Widget\"}");

        // Record an update operation with before/after objects
        var before = new { Id = 1, Name = "Old Product" };
        var after = new { Id = 1, Name = "New Product" };
        await _test._sut.RecordAsync(1, OperationType.Update, 42, before, after);

        // Query all operations for a specific entity
        var productTrail = await _test._sut.GetEntityTrailAsync("Product", 1);
        Console.WriteLine($"Found {productTrail.Count} operations for Product 1");

        // Query with filter
        var createOperations = await _test._sut.QueryAsync(new AuditTrailFilter 
        {
            EntityType = "Product",
            OperationType = OperationType.Create
        });
        Console.WriteLine($"Found {createOperations.Count} create operations");

        // Get recent operations with limit
        var recent = await _test._sut.GetRecentAsync(limit: 10);
        Console.WriteLine($"Found {recent.Count} recent operations");

        // Get summary statistics
        var summary = await _test._sut.GetSummaryAsync();
        Console.WriteLine($"Total entries: {summary.TotalEntries}");
        Console.WriteLine($"Operations by type: {string.Join(", ", summary.ByOperation.Keys)}");

        // Purge old entries
        var deletedCount = await _test._sut.PurgeAsync(DateTime.UtcNow.AddDays(-30));
        Console.WriteLine($"Deleted {deletedCount} old entries");
    }
}
```

## Bulk Import/Export

The `BulkImportExportEngine<T>` class in `src/DotNet.SQLite.CrudGenerator/BulkTransfer/BulkImportExportEngine.cs` 
provides high-performance, asynchronous bulk import and export capabilities for SQLite databases. 
It supports streaming, configurable batching, real-time progress reporting, and optional durable checkpointing.

### Features

- Async bulk import from JSON, CSV, and XML formats
- Async bulk export to JSON, CSV, and XML formats
- Configurable batch sizes and timeouts
- Real-time progress reporting via `IProgress<BulkTransferProgress>`
- Automatic retry handling for transient SQLite lock errors
- Optional audit trail integration
- Checkpointing for long-running operations
- Support for filtering during export
- Transformation support during transfer operations

### Usage Example

Here's an example demonstrating how to use the bulk import engine to import products from a JSON file:

```csharp
using DotNet.SQLite.CrudGenerator.BulkTransfer;
using DotNet.SQLite.CrudGenerator.Data;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

public class BulkImportExample
{
    public static async Task Main()
    {
        // Setup services (typically done via dependency injection)
        var connectionString = "Data Source=sample.db;Version=3;";
        var repository = new SqliteRepository<Product, int>(connectionString);
        var exportService = new DataExportService();
        var bulkEngine = new BulkImportExportEngine<Product>(repository, exportService);

        // Import from JSON file
        await using var stream = File.OpenRead("products.json");
        var result = await bulkEngine.ImportFromStreamAsync(
            stream,
            ImportFormat.Json,
            progress: new Progress<BulkTransferProgress>(p =>
            {
                Console.WriteLine($"Progress: {p.Processed}/{p.Total} entities " +
                                  $"(Success: {p.Succeeded}, Failed: {p.Failed})");
            }),
            CancellationToken.None);

        Console.WriteLine($"Import completed: {result.Succeeded} succeeded, {result.Failed} failed.");
        Console.WriteLine($"Duration: {result.Duration}");
    }
}
```

And here's an example for exporting orders to a CSV file:

```csharp
using DotNet.SQLite.CrudGenerator.BulkTransfer;
using DotNet.SQLite.CrudGenerator.Data;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using System;
using System.IO;
using System.Threading.Tasks;

public class BulkExportExample
{
    public static async Task Main()
    {
        // Setup services
        var connectionString = "Data Source=sample.db;Version=3;";
        var repository = new SqliteRepository<Order, int>(connectionString);
        var exportService = new DataExportService();
        var bulkEngine = new BulkImportExportEngine<Order>(repository, exportService);

        // Export to CSV file
        await using var stream = File.Create("orders.csv");
        var result = await bulkEngine.ExportToStreamAsync(
            stream,
            ExportFormat.Csv,
            progress: new Progress<BulkTransferProgress>(p =>
            {
                Console.WriteLine($"Exported {p.Processed} of {p.Total} orders");
            }),
            CancellationToken.None);

        Console.WriteLine($"Export completed: {result.TotalExported} orders exported.");
        Console.WriteLine($"File size: {result.BytesWritten} bytes");
    }
}
```

### Advanced Usage

The engine also supports:
- Importing from `IAsyncEnumerable<T>` for streaming large datasets
- Filtered export using predicates
- Transfer operations (import then export) with optional transformation
- Checkpointing for resumable operations
- Audit trail integration when provided with an `AuditTrailService`

For more details on configuration options, see the `BulkTransferOptions` class.