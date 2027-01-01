using HomeBlaze.Storage.Abstractions;
using Moq;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Components.Tests.Models;

/// <summary>A subject that is part of no configuration, such as a file, which its edit component saves.</summary>
[InterceptorSubject]
public partial class SavedFileSubject : IStorageFile
{
    public string Name => "Saved.json";

    public string FullPath => Name;

    public IStorageContainer Storage { get; } = Mock.Of<IStorageContainer>();

    public partial long FileSize { get; set; }

    public partial DateTime LastModified { get; set; }

    /// <summary>Called when its edit component saves, to act as a storage that replaces the subject of a written file.</summary>
    public Action? Saved { get; set; }

    public Task<Stream> ReadAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task WriteAsync(Stream content, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task OnFileChangedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
