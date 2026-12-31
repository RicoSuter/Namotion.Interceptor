using System.Reflection;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>
/// The test data folder of the project. The host runs on a copy in the output folder, which tests change and the host
/// factory resets from here; nothing writes to this folder.
/// </summary>
public static class TestDataSource
{
    /// <summary>
    /// Gets the full path of the folder.
    /// </summary>
    public static string DirectoryPath { get; } = typeof(TestDataSource).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "TestDataSourceDirectory")
        .Value!;
}
