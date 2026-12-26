using Bunit;
using HomeBlaze.Components.Abstractions;
using Microsoft.AspNetCore.Components;
using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// The tests of an edit dialog that keeps a stored secret only for the host address it was stored with: the dialog has
/// the name as its first text field, the host address as its second and the secret as its password field, and the subject
/// has the properties <c>Name</c> and <c>HostAddress</c>. Linked into the test projects of such devices, as
/// <see cref="WidgetAccessTestBase"/> is.
/// </summary>
public abstract class HostSecretEditComponentTestBase<TSubject, TComponent> : WidgetAccessTestBase
    where TSubject : class, IInterceptorSubject
    where TComponent : IComponent, ISubjectEditComponent
{
    /// <summary>The host address of the subject that <see cref="CreateSubject"/> creates.</summary>
    protected const string HostAddress = "192.0.2.1";

    private readonly Func<string?, TSubject> _createSubject;
    private readonly Func<TSubject, string?> _getSecret;

    /// <param name="createSubject">Creates a subject with the host address <see cref="HostAddress"/> and the secret.</param>
    /// <param name="getSecret">Gets the stored secret of the subject.</param>
    protected HostSecretEditComponentTestBase(Func<string?, TSubject> createSubject, Func<TSubject, string?> getSecret)
    {
        _createSubject = createSubject;
        _getSecret = getSecret;
    }

    [Fact]
    public async Task WhenTheHostAddressChanges_ThenSavingRemovesTheStoredSecretBeforeItWritesTheHost()
    {
        // Arrange
        var subject = CreateSubject("stored-secret");
        var recorder = new ValueAtWriteRecorder<TSubject>(subject, "HostAddress", _getSecret);
        var rendered = RenderForm(subject);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = "192.0.2.2" });
        var isValidWithoutSecret = rendered.Instance.IsValid;
        var markupWithoutSecret = rendered.Markup;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        var isValidWithSecret = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutSecret);
        Assert.Contains("the host address has changed", markupWithoutSecret, StringComparison.Ordinal);
        Assert.DoesNotContain("leave empty to keep the current one", markupWithoutSecret, StringComparison.Ordinal);
        Assert.True(isValidWithSecret);
        Assert.Equal([null], recorder.Values);
        Assert.Equal("192.0.2.2", GetValue(subject, "HostAddress"));
        Assert.Equal("new-secret", _getSecret(subject));
    }

    [Fact]
    public async Task WhenTheHostAddressChangesWhileTheDialogIsOpen_ThenANewSecretIsSavedOnlyWithTheShownHost()
    {
        // Arrange
        var subject = CreateSubject("stored-secret");
        var rendered = RenderForm(subject);
        Member(subject, "HostAddress").SetValue("192.0.2.9");
        var recorder = new ValueAtWriteRecorder<TSubject>(subject, "HostAddress", _getSecret);

        // Act
        var isValidWithoutSecret = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutSecret);
        Assert.Equal([null], recorder.Values);
        Assert.Equal(HostAddress, GetValue(subject, "HostAddress"));
        Assert.Equal("new-secret", _getSecret(subject));
    }

    [Fact]
    public async Task WhenTheHostIsUnchanged_ThenSavingKeepsTheSecret()
    {
        // Arrange
        var subject = CreateSubject("stored-secret");
        var rendered = RenderForm(subject);

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "Basement" });
        var isValid = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValid);
        Assert.Contains("leave empty to keep the current one", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("stored-secret", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("Basement", GetValue(subject, "Name"));
        Assert.Equal(HostAddress, GetValue(subject, "HostAddress"));
        Assert.Equal("stored-secret", _getSecret(subject));
    }

    [Fact]
    public async Task WhenNoSecretIsStored_ThenOneIsRequired()
    {
        // Arrange
        var subject = CreateSubject(secret: null);
        var rendered = RenderForm(subject);
        var isValidWithoutSecret = rendered.Instance.IsValid;

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        var isValidWithSecret = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutSecret);
        Assert.True(isValidWithSecret);
        Assert.Equal("new-secret", _getSecret(subject));
    }

    /// <summary>Creates an attached subject with the host address <see cref="HostAddress"/> and the secret.</summary>
    protected TSubject CreateSubject(string? secret) => Attach(_createSubject(secret));

    protected IRenderedComponent<TComponent> RenderForm(TSubject subject) =>
        Render<TComponent>(parameters => parameters.TryAdd(nameof(ISubjectComponent.Subject), (IInterceptorSubject)subject));

    private static object? GetValue(TSubject subject, string propertyName) => Member(subject, propertyName).GetValue();
}
