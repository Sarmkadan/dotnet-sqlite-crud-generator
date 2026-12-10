#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Reflection;
using System.Text;
using System.Threading;
using DotNet.SQLite.CrudGenerator.Attributes;
using DotNet.SQLite.CrudGenerator.Configuration;
using DotNet.SQLite.CrudGenerator.Exceptions;
using DotNet.SQLite.CrudGenerator.Models;
using DotNet.SQLite.CrudGenerator.Constants;
using Microsoft.Extensions.Logging;

namespace DotNet.SQLite.CrudGenerator.Services;

/// <summary>
/// Service for generating CRUD operations, migrations, and gRPC services from C# models.
/// </summary>
public sealed class GenerationService
{
    private readonly string _outputPath;
    private readonly string _namespace;
    private readonly SoftDeleteOptions _softDeleteOptions;
    private readonly CodeWriter _codeWriter;

    /// <summary>
    /// Initializes a new instance of the <see cref="GenerationService"/> class using the specified options.
    /// </summary>
    /// <param name="options">The generation options. Validated before any work is done.</param>
    /// <param name="softDeleteOptions">Optional soft-delete configuration.</param>
    /// <param name="logger">Optional logger for file writes.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
    /// <exception cref="OptionsValidationException">Thrown when <paramref name="options"/> fails validation.</exception>
    public GenerationService(CrudGeneratorOptions options, SoftDeleteOptions? softDeleteOptions = null, ILogger<CodeWriter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _outputPath = options.OutputDirectory;
        _namespace = options.Namespace;
        _softDeleteOptions = softDeleteOptions ?? new SoftDeleteOptions { Enabled = false };
        _codeWriter = new CodeWriter(logger);
        Directory.CreateDirectory(_outputPath);
    }

    public GenerationService(string outputPath = "./Generated", SoftDeleteOptions? softDeleteOptions = null, ILogger<CodeWriter>? logger = null)
        : this(new CrudGeneratorOptions { OutputDirectory = outputPath }, softDeleteOptions, logger)
    {
    }

    /// <summary>
    /// Generates a repository interface for a given entity type.
    /// Supports both single-column primary keys and composite primary keys declared via
    /// <see cref="CompositeKeyAttribute"/>.
    /// </summary>
    public async Task<string> GenerateRepositoryInterfaceAsync(Type entityType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entityType);

        ValidateEntityType(entityType);

        var compositeKeyProps = GetCompositeKeyProperties(entityType);

        // Build key parameter list: "int id" for single-key, or "Guid userId, Guid roleId" for composite.
        string keyParams;
        string keyArgs;
        if (compositeKeyProps.Count >= 2)
        {
            keyParams = string.Join(", ", compositeKeyProps.Select(p => $"{GetFriendlyTypeName(p.PropertyType)} {ToCamelCase(p.Name)}"));
            keyArgs = string.Join(", ", compositeKeyProps.Select(p => ToCamelCase(p.Name)));
        }
        else
        {
            keyParams = "int id";
            keyArgs = "id";
        }

        var sb = new StringBuilder();
        AppendFileHeader(sb);
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Threading;");
        sb.AppendLine("using System.Threading.Tasks;");
        // Add using directive for the entity's namespace if it's different from the generated namespace
        if (!string.IsNullOrEmpty(entityType.Namespace) && !entityType.Namespace.Equals(_namespace, StringComparison.Ordinal))
        {
            sb.AppendLine($"using {entityType.Namespace};");
        }
        sb.AppendLine();
        sb.AppendLine($"namespace {_namespace};");
        sb.AppendLine();
        sb.AppendLine($"/// <summary>");
        sb.AppendLine($"/// Repository interface for {entityType.Name} entities.");
        sb.AppendLine($"/// </summary>");
        sb.AppendLine($"public interface I{entityType.Name}Repository");
        sb.AppendLine("{");
        sb.AppendLine($" Task<{entityType.Name}?> GetByIdAsync({keyParams}, CancellationToken cancellationToken = default);");

        sb.AppendLine($" Task<IEnumerable<{entityType.Name}>> GetAllAsync(CancellationToken cancellationToken = default);");

        sb.AppendLine($" Task<{entityType.Name}> AddAsync({entityType.Name} entity, CancellationToken cancellationToken = default);");
        sb.AppendLine($" Task<bool> UpdateAsync({entityType.Name} entity, CancellationToken cancellationToken = default);");

        // Update DeleteAsync to use soft-delete when enabled
        if (_softDeleteOptions.Enabled)
        {
            sb.AppendLine($" Task<bool> DeleteAsync({keyParams}, CancellationToken cancellationToken = default);");
        }
        else
        {
            sb.AppendLine($" Task<bool> DeleteAsync({keyParams}, CancellationToken cancellationToken = default);");
        }
        sb.AppendLine("}");

        var filePath = Path.Combine(_outputPath, $"I{entityType.Name}Repository.cs");
        await _codeWriter.WriteAsync(filePath, sb.ToString(), cancellationToken);

        return filePath;
    }

    /// <summary>
    /// Generates a migration SQL script for a given entity type.
    /// Supports both single-column primary keys (conventional <c>Id</c> property) and
    /// composite primary keys declared via <see cref="CompositeKeyAttribute"/>.
    /// </summary>
    public async Task<string> GenerateMigrationAsync(Type entityType, string migrationName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(migrationName);

        ValidateEntityType(entityType);
        ValidateMigrationName(migrationName);

        var sb = new StringBuilder();
        sb.AppendLine($"-- Migration: {migrationName}");
        sb.AppendLine($"-- Entity: {entityType.Name}");
        sb.AppendLine($"-- Generated: {DateTime.UtcNow:O}");
        sb.AppendLine();

        var properties = entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var compositeKeyProps = GetCompositeKeyProperties(entityType);

        var columns = compositeKeyProps.Count >= 2
            ? GenerateCompositeKeyColumnDefinitions(properties, compositeKeyProps)
            : GenerateColumnDefinitions(properties);

        // Add IsDeleted column when soft-delete is enabled
        if (_softDeleteOptions.Enabled && !columns.Any(c => c.Contains(_softDeleteOptions.ColumnName)))
        {
            columns.Insert(1, $"{_softDeleteOptions.ColumnName} INTEGER NOT NULL DEFAULT {_softDeleteOptions.ActiveValue}");
        }

        sb.AppendLine($"CREATE TABLE IF NOT EXISTS {entityType.Name}s (");
        sb.AppendLine(string.Join(",\n    ", columns));
        sb.AppendLine(");");

        var filePath = Path.Combine(_outputPath, $"{DateTime.UtcNow:yyyyMMddHHmmss}_{migrationName}.sql");

        var outputFullPath = Path.GetFullPath(_outputPath);
        var outputPrefix = Path.EndsInDirectorySeparator(outputFullPath)
            ? outputFullPath
            : outputFullPath + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(filePath).StartsWith(outputPrefix, StringComparison.Ordinal))
        {
            throw new GenerationException($"Migration file path escapes the output directory. (Parameter '{nameof(migrationName)}')");
        }

        await _codeWriter.WriteAsync(filePath, sb.ToString(), cancellationToken);

        return filePath;
    }

    /// <summary>
    /// Validates that a migration name is safe to embed in a file name and in a single-line SQL comment.
    /// </summary>
    /// <param name="migrationName">The migration name to validate.</param>
    /// <exception cref="ArgumentException">
    /// Thrown when the name is empty or whitespace, contains control characters (including line breaks),
    /// invalid file name characters, path separators, or <c>..</c>.
    /// </exception>
    private static void ValidateMigrationName(string migrationName)
    {
        if (string.IsNullOrWhiteSpace(migrationName))
        {
            throw new ArgumentException("Migration name must not be empty or whitespace.", nameof(migrationName));
        }

        if (migrationName.Any(char.IsControl))
        {
            throw new ArgumentException("Migration name must not contain control characters or line breaks.", nameof(migrationName));
        }

        if (migrationName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || migrationName.IndexOfAny(['/', '\\']) >= 0
            || migrationName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Migration name must not contain path separators, invalid file name characters, or '..'.", nameof(migrationName));
        }
    }

    /// <summary>
    /// Generates a gRPC service definition for a given entity type.
    /// Nullable reference type properties (e.g. <c>string?</c>) and nullable value types
    /// (e.g. <c>int?</c>) are emitted with the proto3 <c>optional</c> modifier so that absent
    /// fields are not confused with default values and do not cause <see cref="NullReferenceException"/>
    /// in generated service stubs.
    /// </summary>
    public async Task<string> GenerateGrpcServiceAsync(Type entityType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entityType);

        ValidateEntityType(entityType);

        var sb = new StringBuilder();
        sb.AppendLine("syntax = \"proto3\";");
        sb.AppendLine();
        sb.AppendLine($"package generated.{entityType.Name.ToLower()};");
        sb.AppendLine();
        sb.AppendLine($"message {entityType.Name}Request {{");
        sb.AppendLine("    int32 id = 1;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine($"message {entityType.Name}Response {{");

        var properties = entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        int fieldNumber = 1;

        foreach (var prop in properties)
        {
            var underlying = Nullable.GetUnderlyingType(prop.PropertyType);
            var isNullable = underlying is not null;
            var resolvedType = underlying ?? prop.PropertyType;
            var protoType = MapCSharpToProtoType(resolvedType);
            var modifier = isNullable ? "optional " : "";
            sb.AppendLine($"    {modifier}{protoType} {prop.Name.ToLower()} = {fieldNumber};");
            fieldNumber++;
        }

        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine($"service {entityType.Name}Service {{");
        sb.AppendLine($"    rpc Get({entityType.Name}Request) returns ({entityType.Name}Response);");
        sb.AppendLine($"    rpc Create({entityType.Name}Response) returns ({entityType.Name}Response);");
        sb.AppendLine($"    rpc Update({entityType.Name}Response) returns ({entityType.Name}Response);");
        sb.AppendLine($"    rpc Delete({entityType.Name}Request) returns ({entityType.Name}Response);");
        sb.AppendLine("}");

        var filePath = Path.Combine(_outputPath, $"{entityType.Name}.proto");
        await _codeWriter.WriteAsync(filePath, sb.ToString(), cancellationToken);

        return filePath;
    }

    /// <summary>
    /// Validates that a type is a valid entity.
    /// </summary>
    private void ValidateEntityType(Type entityType)
    {
        var properties = entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        var hasCompositeKey = GetCompositeKeyProperties(entityType).Count > 0;

        if (!hasCompositeKey && !properties.Any(p => p.Name == "Id"))
            throw new GenerationException($"Entity must have an 'Id' property. (Parameter '{entityType.Name}')");

        if (properties.Length < 2)
            throw new GenerationException($"Entity must have at least 2 properties. (Parameter '{entityType.Name}')");
    }

    private static void AppendFileHeader(StringBuilder sb)
    {
        sb.AppendLine("// =============================================================================");
        sb.AppendLine("// Author: Vladyslav Zaiets | https://sarmkadan.com");
        sb.AppendLine("// CTO & Software Architect");
        sb.AppendLine("// =============================================================================");
        sb.AppendLine();
    }

    private static string ToCamelCase(string value) =>
        char.ToLowerInvariant(value[0]) + value[1..];

    private static List<PropertyInfo> GetCompositeKeyProperties(Type entityType) =>
        entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<CompositeKeyAttribute>() is not null)
            .OrderBy(p => p.GetCustomAttribute<CompositeKeyAttribute>()!.Order)
            .ToList();

    private List<string> GenerateColumnDefinitions(PropertyInfo[] properties)
    {
        var columns = new List<string>();

        // Id column must come first as the primary key.
        var idProp = Array.Find(properties, p => p.Name == "Id");
        if (idProp is not null)
            columns.Add("Id INTEGER PRIMARY KEY AUTOINCREMENT");

        // Add IsDeleted column when soft-delete is enabled
        if (_softDeleteOptions.Enabled && !columns.Any(c => c.Contains(_softDeleteOptions.ColumnName)))
        {
            columns.Add($"{_softDeleteOptions.ColumnName} INTEGER NOT NULL DEFAULT {_softDeleteOptions.ActiveValue}");
        }

        foreach (var prop in properties)
        {
            if (prop.Name == "Id") continue;

            columns.Add(GetColumnDefinition(prop));
        }

        return columns;
    }

    /// <summary>
    /// Builds the column definition for a non-key property. <c>CreatedAt</c> and <c>UpdatedAt</c>
    /// are always NOT NULL TEXT; every other column takes its type from <see cref="SqliteTypeMapper"/>
    /// and is NOT NULL only when <see cref="IsNotNullable"/> holds.
    /// </summary>
    private static string GetColumnDefinition(PropertyInfo prop)
    {
        if (prop.Name is "CreatedAt" or "UpdatedAt")
            return $"{prop.Name} TEXT NOT NULL";

        var notNull = IsNotNullable(prop) ? " NOT NULL" : "";
        return $"{prop.Name} {SqliteTypeMapper.GetColumnType(prop.PropertyType)}{notNull}";
    }

    private List<string> GenerateCompositeKeyColumnDefinitions(PropertyInfo[] properties, List<PropertyInfo> compositeKeyProps)
    {
        var columns = new List<string>();
        var compositeKeyNames = compositeKeyProps.Select(p => p.Name).ToHashSet();

        // Emit column definitions for all properties (no single PRIMARY KEY inline).
        foreach (var prop in properties)
        {
            string columnDef;
            if (compositeKeyNames.Contains(prop.Name))
            {
                // Composite key columns are always NOT NULL.
                columnDef = $"{prop.Name} {SqliteTypeMapper.GetColumnType(prop.PropertyType)} NOT NULL";
            }
            else
            {
                columnDef = GetColumnDefinition(prop);
            }

            columns.Add(columnDef);
        }

        // Append the composite PRIMARY KEY constraint.
        var pkCols = string.Join(", ", compositeKeyProps.Select(p => p.Name));
        columns.Add($"PRIMARY KEY ({pkCols})");

        return columns;
    }

    /// <summary>
    /// Returns a C# friendly type name suitable for use in generated source files.
    /// </summary>
    private static string GetFriendlyTypeName(Type type)
    {
        if (type == typeof(int)) return "int";
        if (type == typeof(long)) return "long";
        if (type == typeof(string)) return "string";
        if (type == typeof(Guid)) return "Guid";
        if (type == typeof(decimal)) return "decimal";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(DateTime)) return "DateTime";
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null) return $"{GetFriendlyTypeName(underlying)}?";
        return type.Name;
    }


    /// <summary>
    /// Returns <see langword="true"/> when a property cannot hold a null value.
    /// Value types are always non-nullable; reference types are non-nullable when they carry
    /// a <see cref="System.ComponentModel.DataAnnotations.RequiredAttribute"/>.
    /// Nullable value types (<c>int?</c>, <c>decimal?</c>, etc.) are treated as nullable.
    /// </summary>
    private static bool IsNotNullable(PropertyInfo prop)
    {
        // Nullable<T> value types (int?, decimal?, …) are explicitly nullable.
        if (Nullable.GetUnderlyingType(prop.PropertyType) is not null)
            return false;

        // Non-nullable value types are never null.
        if (prop.PropertyType.IsValueType)
            return true;

        // Reference types are non-nullable when decorated with [Required].
        return prop.GetCustomAttribute<System.ComponentModel.DataAnnotations.RequiredAttribute>() is not null;
    }

    private string MapCSharpToProtoType(Type type) => type switch
    {
        _ when type == typeof(string) => "string",
        _ when type == typeof(int) => "int32",
        _ when type == typeof(long) => "int64",
        _ when type == typeof(decimal) => "double",
        _ when type == typeof(bool) => "bool",
        _ when type == typeof(DateTime) => "string",
        _ => "string"
    };

    /// <summary>
    /// Generates a repository implementation for a given entity type.
    /// Supports both single-column primary keys and composite primary keys declared via
    /// <see cref="CompositeKeyAttribute"/>.
    /// </summary>
    public async Task<string> GenerateRepositoryImplementationAsync(Type entityType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entityType);

        ValidateEntityType(entityType);

        var compositeKeyProps = GetCompositeKeyProperties(entityType);
        var isComposite = compositeKeyProps.Count >= 2;
        var softDeleteEnabled = _softDeleteOptions.Enabled;
        var tableName = $"{entityType.Name}s";

        // Build key parameter list: "int id" for single-key, or "Guid userId, Guid roleId" for composite.
        string keyParams;
        string keyArgs;
        string keyType;
        string keyWhere;
        if (isComposite)
        {
            keyParams = string.Join(", ", compositeKeyProps.Select(p => $"{GetFriendlyTypeName(p.PropertyType)} {ToCamelCase(p.Name)}"));
            keyArgs = string.Join(", ", compositeKeyProps.Select(p => ToCamelCase(p.Name)));
            // The base Repository<T, TKey> key is a tuple of the key property types, in key order.
            keyType = $"({string.Join(", ", compositeKeyProps.Select(p => GetFriendlyTypeName(p.PropertyType)))})";
            keyWhere = string.Join(" AND ", compositeKeyProps.Select((p, i) => $"{p.Name} = @key{i}"));
        }
        else
        {
            keyParams = "int id";
            keyArgs = "id";
            keyType = "int";
            keyWhere = "Id = @id";
        }

        // Binds the "id" key (a tuple's Item1..n for composite keys) to the command parameters.
        void AppendKeyBindings(StringBuilder target)
        {
            if (isComposite)
            {
                for (var i = 0; i < compositeKeyProps.Count; i++)
                    target.AppendLine($"        command.Parameters.AddWithValue(\"@key{i}\", id.Item{i + 1});");
            }
            else
            {
                target.AppendLine("        command.Parameters.AddWithValue(\"@id\", id);");
            }
        }

        var sb = new StringBuilder();
        AppendFileHeader(sb);
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Threading;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine("using System.Data.Common;");
        sb.AppendLine("using DotNet.SQLite.CrudGenerator.Data;");
        sb.AppendLine("using DotNet.SQLite.CrudGenerator.Interfaces;");
        sb.AppendLine("using Microsoft.Data.Sqlite;");
        sb.AppendLine("using Microsoft.Extensions.Logging;");
        // Mirror the interface generator: import the entity's namespace so the implementation compiles for models outside the generated namespace
        if (!string.IsNullOrEmpty(entityType.Namespace) && !entityType.Namespace.Equals(_namespace, StringComparison.Ordinal))
        {
            sb.AppendLine($"using {entityType.Namespace};");
        }
        sb.AppendLine();
        sb.AppendLine($"namespace {_namespace};");
        sb.AppendLine();
        sb.AppendLine($"/// <summary>");
        sb.AppendLine($"/// Repository implementation for {entityType.Name} entities.");
        sb.AppendLine($"/// </summary>");
        sb.AppendLine($"public sealed class {entityType.Name}Repository : Repository<{entityType.Name}, {keyType}>, I{entityType.Name}Repository");
        sb.AppendLine("{");
        sb.AppendLine($"    /// <summary>");
        sb.AppendLine($"    /// Initializes a new instance of the <see cref=\"{entityType.Name}Repository\"/> class.");
        sb.AppendLine($"    /// </summary>");
        sb.AppendLine($"    /// <param name=\"database\">The database connection.</param>");
        sb.AppendLine($"    /// <param name=\"logger\">The logger.</param>");
        sb.AppendLine($"    public {entityType.Name}Repository(DatabaseConnection database, ILogger<{entityType.Name}Repository>? logger = null)");
        sb.AppendLine("        : base(database, logger)");
        sb.AppendLine("    {");
        sb.AppendLine("    }");
        sb.AppendLine();

        // Generate GetByIdAsync
        if (isComposite)
        {
            sb.AppendLine($"    public override async Task<{entityType.Name}?> GetByIdAsync({keyType} id, CancellationToken cancellationToken = default)");
            sb.AppendLine("    {");
            sb.AppendLine("        await _database.OpenAsync(cancellationToken);");
            sb.AppendLine();
            sb.AppendLine("        using var command = _database.Connection.CreateCommand();");
            sb.AppendLine($"        command.CommandText = \"SELECT * FROM {tableName} WHERE {keyWhere} LIMIT 1\";");
            AppendKeyBindings(sb);
            sb.AppendLine();
            sb.AppendLine("        using var reader = await command.ExecuteReaderAsync(cancellationToken);");
            sb.AppendLine("        return await reader.ReadAsync(cancellationToken) ? MapFromReader(reader) : null;");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine($"    public Task<{entityType.Name}?> GetByIdAsync({keyParams}, CancellationToken cancellationToken = default)");
            sb.AppendLine($"        => GetByIdAsync(({keyArgs}), cancellationToken);");
        }
        else
        {
            sb.AppendLine($"    public override async Task<{entityType.Name}?> GetByIdAsync({keyParams}, CancellationToken cancellationToken = default)");
            sb.AppendLine("    {");
            sb.AppendLine($"        return await base.GetByIdAsync({keyArgs}, cancellationToken);");
            sb.AppendLine("    }");
        }
        sb.AppendLine();

        // Generate GetAllAsync. Soft-delete and composite-key entities re-query the table rather than
        // reading the base cache, because the generated DeleteAsync does not invalidate that cache.
        if (softDeleteEnabled || isComposite)
        {
            sb.AppendLine($"    public override async Task<IEnumerable<{entityType.Name}>> GetAllAsync(CancellationToken cancellationToken = default)");
            sb.AppendLine("    {");
            sb.AppendLine("        await _database.OpenAsync(cancellationToken);");
            sb.AppendLine();
            sb.AppendLine("        using var command = _database.Connection.CreateCommand();");
            if (softDeleteEnabled)
            {
                sb.AppendLine($"        command.CommandText = \"SELECT * FROM {tableName} WHERE {_softDeleteOptions.ColumnName} = @active\";");
                sb.AppendLine($"        command.Parameters.AddWithValue(\"@active\", {_softDeleteOptions.ActiveValue});");
            }
            else
            {
                sb.AppendLine($"        command.CommandText = \"SELECT * FROM {tableName}\";");
            }
            sb.AppendLine();
            sb.AppendLine("        using var reader = await command.ExecuteReaderAsync(cancellationToken);");
            sb.AppendLine($"        var results = new List<{entityType.Name}>();");
            sb.AppendLine("        while (await reader.ReadAsync(cancellationToken))");
            sb.AppendLine("            results.Add(MapFromReader(reader));");
            sb.AppendLine("        return results;");
            sb.AppendLine("    }");
        }
        else
        {
            sb.AppendLine($"    public override async Task<IEnumerable<{entityType.Name}>> GetAllAsync(CancellationToken cancellationToken = default)");
            sb.AppendLine("    {");
            sb.AppendLine("        return await base.GetAllAsync(cancellationToken);");
            sb.AppendLine("    }");
        }
        sb.AppendLine();

        // Generate AddAsync
        sb.AppendLine($"    public override async Task<{entityType.Name}> AddAsync({entityType.Name} entity, CancellationToken cancellationToken = default)");
        sb.AppendLine("    {");
        sb.AppendLine("        return await base.AddAsync(entity, cancellationToken);");
        sb.AppendLine("    }");
        sb.AppendLine();

        // Generate UpdateAsync
        sb.AppendLine($"    public override async Task<bool> UpdateAsync({entityType.Name} entity, CancellationToken cancellationToken = default)");
        sb.AppendLine("    {");
        sb.AppendLine("        return await base.UpdateAsync(entity, cancellationToken);");
        sb.AppendLine("    }");
        sb.AppendLine();

        // Generate DeleteAsync
        if (softDeleteEnabled || isComposite)
        {
            var deleteSql = softDeleteEnabled
                ? $"UPDATE {tableName} SET {_softDeleteOptions.ColumnName} = @deleted WHERE {keyWhere}"
                : $"DELETE FROM {tableName} WHERE {keyWhere}";
            sb.AppendLine($"    public override async Task<bool> DeleteAsync({keyType} id, CancellationToken cancellationToken = default)");
            sb.AppendLine("    {");
            sb.AppendLine("        await _database.OpenAsync(cancellationToken);");
            sb.AppendLine();
            sb.AppendLine("        using var command = _database.Connection.CreateCommand();");
            sb.AppendLine($"        command.CommandText = \"{deleteSql}\";");
            if (softDeleteEnabled)
            {
                sb.AppendLine($"        command.Parameters.AddWithValue(\"@deleted\", {_softDeleteOptions.DeletedValue});");
            }
            AppendKeyBindings(sb);
            sb.AppendLine();
            sb.AppendLine("        var affected = await command.ExecuteNonQueryAsync(cancellationToken);");
            sb.AppendLine("        return affected > 0;");
            sb.AppendLine("    }");
            if (isComposite)
            {
                sb.AppendLine();
                sb.AppendLine($"    public Task<bool> DeleteAsync({keyParams}, CancellationToken cancellationToken = default)");
                sb.AppendLine($"        => DeleteAsync(({keyArgs}), cancellationToken);");
            }
        }
        else
        {
            sb.AppendLine($"    public override async Task<bool> DeleteAsync({keyParams}, CancellationToken cancellationToken = default)");
            sb.AppendLine("    {");
            sb.AppendLine("        return await base.DeleteAsync(id, cancellationToken);");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");

        var filePath = Path.Combine(_outputPath, $"{entityType.Name}Repository.cs");
        await _codeWriter.WriteAsync(filePath, sb.ToString(), cancellationToken);

        return filePath;
    }
}
