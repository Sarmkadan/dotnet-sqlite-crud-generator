#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Reflection;
using DotNet.SQLite.CrudGenerator.Exceptions;
using DotNet.SQLite.CrudGenerator.Validation;
using Microsoft.Extensions.Logging;

namespace DotNet.SQLite.CrudGenerator.CLI;

/// <summary>
/// Parses command-line arguments into structured command objects.
/// Supports global options, subcommands, and argument validation.
/// </summary>
public sealed class CommandParser
{
    private readonly Dictionary<string, Func<ICommand>> _commandFactories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ICommand> _commandInstances = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<CommandParser>? _logger;

    public CommandParser(ILogger<CommandParser>? logger = null)
    {
        _logger = logger;

        RegisterCommand<SeedCommand>("seed");
    }

    public CommandParser RegisterCommand<T>(string name) where T : ICommand, new()
    {
        ArgumentNullException.ThrowIfNull(name);

        _commandFactories[name] = () => new T();
        _logger?.LogDebug("Registered command {CommandName} with type {CommandType}", name, typeof(T));
        return this;
    }

    public CommandParser RegisterCommand(string name, ICommand instance)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(instance);

        _commandInstances[name] = instance;
        _logger?.LogDebug("Registered command instance {CommandName} with type {CommandType}", name, instance.GetType());
        return this;
    }

    public async Task<int> ParseAndExecuteAsync(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        try
        {
            _logger?.LogDebug("Starting command parse for {CommandName}", args.FirstOrDefault());

            if (args.Length == 0)
            {
                PrintHelp();
                return 0;
            }

            if (args[0] is "-h" or "--help" or "help")
            {
                PrintHelp();
                return 0;
            }

            if (args[0] is "-v" or "--version" or "version")
            {
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                Console.WriteLine($"DotNet.SQLite.CrudGenerator v{version}");
                return 0;
            }

            var commandName = args[0];

            ICommand? command = null;
            if (_commandInstances.TryGetValue(commandName, out var instance))
            {
                command = instance;
            }
            else if (_commandFactories.TryGetValue(commandName, out var factory))
            {
                command = factory();
            }

            if (command is null)
            {
                _logger?.LogWarning("Unknown command {CommandName}", commandName);
                Console.Error.WriteLine($"Unknown command: '{commandName}'");

                // Suggest the closest matching command if any
                var suggestion = FindClosestCommand(commandName);
                if (suggestion is not null)
                {
                    Console.Error.WriteLine($"Did you mean '{suggestion}'?");
                }

                PrintHelp();
                return 1;
            }

            var result = await command.ExecuteAsync(args.Skip(1).ToArray());
            _logger?.LogInformation("Command {CommandName} completed with exit code {ExitCode}", commandName, result);
            return result;
        }
        catch (ValidationException ex)
        {
            _logger?.LogError(ex, "Validation error while parsing or executing command {CommandName}", args.FirstOrDefault());
            Console.Error.WriteLine($"Validation Error: {ex.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Fatal error while parsing or executing command {CommandName}", args.FirstOrDefault());
            Console.Error.WriteLine($"Fatal Error: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Finds the closest matching registered command using Levenshtein distance.
    /// Returns null if no command is within a reasonable edit distance (3).
    /// </summary>
    private string? FindClosestCommand(string input)
    {
        const int maxDistance = 3;
        string? bestMatch = null;
        var bestDist = int.MaxValue;

        var candidates = _commandFactories.Keys
            .Concat(_commandInstances.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var cmd in candidates)
        {
            var dist = LevenshteinDistance(input.ToLowerInvariant(), cmd.ToLowerInvariant());
            if (dist < bestDist && dist <= maxDistance)
            {
                bestDist = dist;
                bestMatch = cmd;
            }
        }

        return bestMatch;
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var n = a.Length;
        var m = b.Length;
        var d = new int[n + 1, m + 1];

        for (var i = 0; i <= n; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= m; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost);
            }
        }

        return d[n, m];
    }

    private void PrintHelp()
    {
        var helpText = @"
DotNet.SQLite.CrudGenerator - Generate CRUD operations from C# models

Usage: dotnet run <command> [options]

Commands:
  generate      Generate CRUD operations, migrations, and gRPC services
  migrate       Execute database migrations
  diff          Compare entity models against the live database schema
  grpc          Generate gRPC service definitions
  list          List all available models for generation
  validate      Validate model definitions
  stats         Show database statistics
  seed          Fill the database with sample Categories, Users, Products and Orders

Global Options:
  -h, --help        Show this help message
  -v, --version     Show version information
  -o, --output      Output directory for generated files
  -v, --verbose     Enable verbose logging

Examples:
  dotnet run generate --model User --output ./Generated
  dotnet run migrate --direction up
  dotnet run diff --verbose
  dotnet run grpc --service ProductService

For more information, visit: https://github.com/sarmkadan/dotnet-sqlite-crud-generator
";
        Console.WriteLine(helpText);
    }
}

public interface ICommand
{
    Task<int> ExecuteAsync(string[] args);
}
