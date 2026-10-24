#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Interfaces;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DotNet.SQLite.CrudGenerator.CLI;

/// <summary>
/// Command for filling the database with sample Categories, Users, Products and Orders.
/// Entities are created through the existing services, so validation and business rules apply.
/// Every run uses a unique tag in usernames, emails, SKUs and order numbers, so it can be repeated safely.
/// </summary>
public sealed class SeedCommand : ICommand
{
    private const int DefaultCount = 10;
    private const int MaxCount = 1000;
    private const int MaxCategories = 5;

    // Intentionally not a valid hash: seeded users cannot log in.
    private const string SeedPasswordHash = "seed-placeholder-no-login";

    private static readonly (string Name, string Description)[] _sampleCategories =
    [
        ("Electronics", "Electronic devices and accessories"),
        ("Books", "Printed and digital books"),
        ("Clothing", "Apparel and footwear"),
        ("Home and Garden", "Furniture, decor and garden supplies"),
        ("Sports", "Sports equipment and outdoor gear"),
    ];

    private static readonly string[] _firstNames = ["Olena", "Andriy", "Maria", "John", "Priya", "Liam", "Sofia", "Kenji", "Amara", "Diego"];
    private static readonly string[] _lastNames = ["Kovalenko", "Smith", "Garcia", "Tanaka", "Okafor", "Novak", "Patel", "Brown", "Rossi", "Ivanova"];
    private static readonly string[] _productNames = ["Laptop", "Headphones", "Keyboard", "Backpack", "Water Bottle", "Desk Lamp", "Notebook", "Running Shoes", "Coffee Mug", "Monitor"];

    private int _count = DefaultCount;
    private string? _databasePath;
    private bool _verbose = false;

    public async Task<int> ExecuteAsync(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!ParseArguments(args))
            return 1;

        try
        {
            // Built directly: DatabaseSettings.ConnectionString adds a "Version=3" keyword that Microsoft.Data.Sqlite rejects.
            var databasePath = _databasePath ?? "crudgenerator.db";
            var connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();

            var services = new ServiceCollection();
            services.AddApplicationServices(connectionString);

            // Keep the console quiet: the services log every created entity at Information level.
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));

            await using var serviceProvider = services.BuildServiceProvider();
            await serviceProvider.InitializeDatabaseAsync();

            using var scope = serviceProvider.CreateScope();
            var categoryRepository = scope.ServiceProvider.GetRequiredService<IRepository<Category, int>>();
            var userService = scope.ServiceProvider.GetRequiredService<UserService>();
            var productService = scope.ServiceProvider.GetRequiredService<ProductService>();
            var orderService = scope.ServiceProvider.GetRequiredService<OrderService>();

            Console.WriteLine($"Seeding database '{databasePath}' with {_count} record(s) per entity...");

            var tag = Guid.NewGuid().ToString("N")[..6];

            var categories = await SeedCategoriesAsync(categoryRepository);
            var users = await SeedUsersAsync(userService, tag);
            var products = await SeedProductsAsync(productService, categories, tag);
            var orders = await SeedOrdersAsync(orderService, users, products, tag);

            Console.WriteLine($"✓ Categories: {categories.Count} (reused existing ones where names matched)");
            Console.WriteLine($"✓ Users:      {users.Count}");
            Console.WriteLine($"✓ Products:   {products.Count}");
            Console.WriteLine($"✓ Orders:     {orders.Count}");

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"✗ Failed to seed database: {ex.Message}");
            return 1;
        }
    }

    private bool ParseArguments(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLower())
            {
                case "-c":
                case "--count":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("--count requires a value");
                        return false;
                    }

                    if (!int.TryParse(args[++i], out _count) || _count < 1 || _count > MaxCount)
                    {
                        Console.Error.WriteLine($"--count must be an integer between 1 and {MaxCount}");
                        return false;
                    }
                    break;

                case "-d":
                case "--database":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("--database requires a value");
                        return false;
                    }
                    _databasePath = args[++i];
                    break;

                case "-v":
                case "--verbose":
                    _verbose = true;
                    break;

                case "-h":
                case "--help":
                    PrintHelp();
                    return false;

                default:
                    Console.Error.WriteLine($"Unknown option: {args[i]}");
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Creates up to <see cref="MaxCategories"/> sample categories, reusing any category with the same name.
    /// </summary>
    private async Task<List<Category>> SeedCategoriesAsync(IRepository<Category, int> categoryRepository)
    {
        var existing = (await categoryRepository.GetAllAsync()).ToList();
        var result = new List<Category>();
        var categoryCount = Math.Clamp(_count, 1, Math.Min(MaxCategories, _sampleCategories.Length));

        for (int i = 0; i < categoryCount; i++)
        {
            var (name, description) = _sampleCategories[i];

            var match = existing.FirstOrDefault(c => c.Name == name);
            if (match is not null)
            {
                result.Add(match);
                continue;
            }

            var category = new Category
            {
                Name = name,
                Description = description,
                DisplayOrder = i + 1,
                IsActive = true
            };
            category.GenerateSlug();

            var created = await categoryRepository.AddAsync(category);
            LogVerbose($"Created category {created.Name} (ID: {created.Id})");
            result.Add(created);
        }

        return result;
    }

    private async Task<List<User>> SeedUsersAsync(UserService userService, string tag)
    {
        var result = new List<User>();

        for (int i = 0; i < _count; i++)
        {
            var firstName = _firstNames[i % _firstNames.Length];
            var lastName = _lastNames[i % _lastNames.Length];
            var localPart = $"{firstName}.{lastName}.{tag}{i + 1}".ToLowerInvariant();

            var user = new User
            {
                Username = localPart,
                Email = $"{localPart}@example.com",
                PasswordHash = SeedPasswordHash,
                FirstName = firstName,
                LastName = lastName,
                Bio = "Sample user created by the seed command.",
                IsActive = true
            };

            var created = await userService.CreateAsync(user);
            LogVerbose($"Created user {created.Username} (ID: {created.Id})");
            result.Add(created);
        }

        return result;
    }

    private async Task<List<Product>> SeedProductsAsync(ProductService productService, IReadOnlyList<Category> categories, string tag)
    {
        var result = new List<Product>();

        for (int i = 0; i < _count; i++)
        {
            var price = Math.Round(9.99m + i * 5.50m, 2);
            var category = categories[i % categories.Count];

            var product = new Product
            {
                Name = $"{_productNames[i % _productNames.Length]} {i + 1}",
                Description = $"Sample product in the {category.Name} category.",
                Sku = $"SEED-{tag}-{i + 1:D4}".ToUpperInvariant(),
                CategoryId = category.Id,
                Price = price,
                Cost = Math.Round(price * 0.6m, 2),
                StockQuantity = 5 + (i * 13) % 100,
                ReorderLevel = 10,
                Unit = "piece",
                IsActive = true
            };

            var created = await productService.CreateAsync(product);
            LogVerbose($"Created product {created.Sku} (ID: {created.Id})");
            result.Add(created);
        }

        return result;
    }

    private async Task<List<Order>> SeedOrdersAsync(OrderService orderService, IReadOnlyList<User> users, IReadOnlyList<Product> products, string tag)
    {
        var result = new List<Order>();

        for (int i = 0; i < _count; i++)
        {
            var user = users[i % users.Count];
            var product = products[i % products.Count];
            var quantity = 1 + i % 3;

            var subtotal = product.Price * quantity;
            var tax = Math.Round(subtotal * 0.2m, 2);
            var discount = i % 4 == 0 ? Math.Round(subtotal * 0.1m, 2) : 0m;

            var order = new Order
            {
                OrderNumber = $"ORD-{tag}-{i + 1:D5}".ToUpperInvariant(),
                UserId = user.Id,
                ItemCount = quantity,
                TaxAmount = tax,
                DiscountAmount = discount,
                TotalAmount = subtotal + tax - discount,
                ShippingAddress = $"{i + 1} Sample Street, Springfield",
                BillingAddress = $"{i + 1} Sample Street, Springfield"
            };

            var created = await orderService.CreateAsync(order);
            LogVerbose($"Created order {created.OrderNumber} (ID: {created.Id})");
            result.Add(created);
        }

        return result;
    }

    private void LogVerbose(string message)
    {
        if (_verbose)
            Console.WriteLine($"  {message}");
    }

    private void PrintHelp()
    {
        Console.WriteLine(@"
seed - Fill the database with sample Categories, Users, Products and Orders

Usage: dotnet run seed [options]

Options:
  -c, --count <n>        Records to create per entity type, 1-1000 (default: 10)
                         Categories are capped at 5 and reuse existing names
  -d, --database <path>  SQLite database file (default: crudgenerator.db)
  -v, --verbose          Print every created record
  -h, --help             Show this help message

Examples:
  dotnet run seed
  dotnet run seed --count 50
  dotnet run seed --count 5 --database ./sample.db
");
    }
}
