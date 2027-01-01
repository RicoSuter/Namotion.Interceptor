using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Components.Tests.Models;

/// <summary>A subject that is part of no configuration, such as a file, which its edit component saves.</summary>
[InterceptorSubject]
public partial class SavedFileSubject
{
    /// <summary>Called when its edit component saves, to act as a storage that replaces the subject of a written file.</summary>
    public Action? Saved { get; set; }
}
