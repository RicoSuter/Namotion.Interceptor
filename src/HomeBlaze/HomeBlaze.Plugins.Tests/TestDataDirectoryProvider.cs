using HomeBlaze.Abstractions;

namespace HomeBlaze.Plugins.Tests;

internal sealed class TestDataDirectoryProvider(string dataDirectory) : IDataDirectoryProvider
{
    public string DataDirectory => dataDirectory;
}
