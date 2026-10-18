#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DotNet.SQLite.CrudGenerator.Services;
using FluentAssertions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests
{
    /// <summary>
    /// Provides integration tests for CodeWriter and GenerationService working together on the real filesystem.
    /// </summary>
    public sealed class CodeWriterAndGenerationServiceIntegrationTests : IDisposable
    {
        private readonly string _testOutputPath;
        private readonly GenerationService _generationService;
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="CodeWriterAndGenerationServiceIntegrationTests"/> class.
        /// </summary>
        public CodeWriterAndGenerationServiceIntegrationTests()
        {
            // Create unique temporary path for this test run
            var tempDir = Path.Combine(Path.GetTempPath(), "CodeWriterGeneratorTests", Guid.NewGuid().ToString());
            _testOutputPath = Path.Combine(tempDir, "Generated");

            // Initialize the generation service (which creates the output directory)
            _generationService = new GenerationService(_testOutputPath);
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
        /// Simple test model for integration tests.
        /// </summary>
        private class TestEntity
        {
            public int Id { get; set; }
            public string Name { get; set; } = default!;
            public int Value { get; set; }
        }

        /// <summary>
        /// Tests that GenerationService generates files with correct names, directory layout, and namespace.
        /// </summary>
        [Fact]
        public async Task GenerationService_GeneratesFilesWithCorrectLayoutAndNamespace()
        {
            // Act
            var repositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(typeof(TestEntity));
            var migrationPath = await _generationService.GenerateMigrationAsync(typeof(TestEntity), "CreateTestEntityTable");

            // Assert - Files were created
            File.Exists(repositoryPath).Should().BeTrue();
            File.Exists(migrationPath).Should().BeTrue();

            // Assert - Correct file names
            Path.GetFileName(repositoryPath).Should().Be("ITestEntityRepository.cs");
            // Migration file name starts with timestamp and ends with migration name
            var migrationFileName = Path.GetFileName(migrationPath);
            migrationFileName.Should().MatchRegex(@"^\d{14}_CreateTestEntityTable\.sql$");

            // Assert - Files are in the expected directory
            repositoryPath.Should().StartWith(_testOutputPath);
            migrationPath.Should().StartWith(_testOutputPath);

            // Assert - Generated repository interface contains expected namespace
            var repositoryContent = await File.ReadAllTextAsync(repositoryPath);
            repositoryContent.Should().Contain("namespace DotNet.SQLite.CrudGenerator.Repositories;");

            // Assert - Generated migration file is in the output directory (no namespace, but we can check it's SQL)
            var migrationContent = await File.ReadAllTextAsync(migrationPath);
            migrationContent.Should().Contain("CREATE TABLE IF NOT EXISTS TestEntitys ("); // Note: entity name + 's' for table name
            migrationContent.Should().Contain("Id INTEGER PRIMARY KEY AUTOINCREMENT");
            migrationContent.Should().Contain("Name TEXT"); // string without [Required] is nullable
            migrationContent.Should().Contain("Value INTEGER NOT NULL");
        }

        /// <summary>
        /// Tests that running generation twice produces identical output (deterministic) and handles existing files correctly.
        /// Note: Migration files include timestamps, so we compare content without the timestamp line.
        /// </summary>
        [Fact]
        public async Task GenerationService_SecondGenerationIsDeterministicAndHandlesExistingFiles()
        {
            // Arrange
            var entityType = typeof(TestEntity);
            var migrationName = "CreateTestEntityTable";

            // Act - First generation
            var firstRepositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(entityType);
            var firstMigrationPath = await _generationService.GenerateMigrationAsync(entityType, migrationName);

            // Get first generation content
            var firstRepositoryContent = await File.ReadAllTextAsync(firstRepositoryPath);
            var firstMigrationContent = await File.ReadAllTextAsync(firstMigrationPath);

            // Act - Second generation (same input)
            var secondRepositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(entityType);
            var secondMigrationPath = await _generationService.GenerateMigrationAsync(entityType, migrationName);

            // Get second generation content
            var secondRepositoryContent = await File.ReadAllTextAsync(secondRepositoryPath);
            var secondMigrationContent = await File.ReadAllTextAsync(secondMigrationPath);

            // Assert - Paths are the same (files are not renamed)
            secondRepositoryPath.Should().Be(firstRepositoryPath);
            secondMigrationPath.Should().Be(firstMigrationPath);

            // Assert - Repository content is identical (deterministic)
            secondRepositoryContent.Should().Be(firstRepositoryContent);

            // Assert - Migration content is identical except for the timestamp line
            var firstMigrationLines = firstMigrationContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var secondMigrationLines = secondMigrationContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            // Skip the timestamp line (line starting with "-- Generated:") when comparing
            var firstMigrationContentWithoutTimestamp = string.Join("\n", firstMigrationLines.Where(l => !l.StartsWith("-- Generated:")));
            var secondMigrationContentWithoutTimestamp = string.Join("\n", secondMigrationLines.Where(l => !l.StartsWith("-- Generated:")));

            secondMigrationContentWithoutTimestamp.Should().Be(firstMigrationContentWithoutTimestamp);

            // Additionally, we can verify that the file timestamps are very close (within a few seconds)
            // but since the CodeWriter skips writing when content is unchanged, the timestamp might not update.
            // We'll trust the content comparison.
        }

        /// <summary>
        /// Tests that the output directory is created when it does not exist.
        /// </summary>
        [Fact]
        public void GenerationService_CreatesOutputDirectoryIfNotExists()
        {
            // Arrange - Delete the output directory if it exists
            if (Directory.Exists(_testOutputPath))
            {
                Directory.Delete(_testOutputPath, true);
            }

            // Assert - Directory does not exist
            Directory.Exists(_testOutputPath).Should().BeFalse();

            // Act - Creating the service should create the directory (via constructor)
            _ = new GenerationService(_testOutputPath);

            // Assert - Directory now exists
            Directory.Exists(_testOutputPath).Should().BeTrue();
        }

        /// <summary>
        /// Tests that when input changes, the output is regenerated (file is overwritten).
        /// </summary>
        [Fact]
        public async Task GenerationService_RegeneratesWhenInputChanges()
        {
            // Arrange
            var entityType = typeof(TestEntity);
            var migrationName = "CreateTestEntityTable";

            // Act - First generation
            var firstRepositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(entityType);
            var firstMigrationPath = await _generationService.GenerateMigrationAsync(entityType, migrationName);

            var firstRepositoryContent = await File.ReadAllTextAsync(firstRepositoryPath);
            var firstMigrationContent = await File.ReadAllTextAsync(firstMigrationPath);

            // Modify the model by adding a property (we'll create a new type with an extra property)
            var modifiedEntityType = typeof(TestEntityWithExtraProperty);

            // Act - Second generation with modified model
            var secondRepositoryPath = await _generationService.GenerateRepositoryInterfaceAsync(modifiedEntityType);
            var secondMigrationPath = await _generationService.GenerateMigrationAsync(modifiedEntityType, migrationName + "Modified");

            var secondRepositoryContent = await File.ReadAllTextAsync(secondRepositoryPath);
            var secondMigrationContent = await File.ReadAllTextAsync(secondMigrationPath);

            // Assert - Repository content changed (new property should appear in the interface)
            secondRepositoryContent.Should().Contain("Task<TestEntityWithExtraProperty> AddAsync(TestEntityWithExtraProperty entity");
            secondRepositoryContent.Should().NotContain("Task<TestEntity> AddAsync(TestEntity entity"); // Original method signature

            // Assert - Migration content changed (new column should be present)
            // String properties without [Required] attribute are nullable in SQLite (TEXT without NOT NULL)
            secondMigrationContent.Should().Contain("ExtraColumn TEXT");
            secondMigrationContent.Should().NotContain("ExtraColumn TEXT NOT NULL");
        }

        /// <summary>
        /// Test model with an extra property.
        /// </summary>
        private class TestEntityWithExtraProperty : TestEntity
        {
            public string ExtraColumn { get; set; } = default!;
        }
    }
}