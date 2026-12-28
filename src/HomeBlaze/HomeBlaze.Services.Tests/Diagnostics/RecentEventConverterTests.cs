using System.Text;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Diagnostics;

public class RecentEventConverterTests
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static RecentEventEntry Convert(IEvent @event, FakePathResolver? resolver, IInterceptorSubject? source = null) =>
        RecentEventConverter.Convert(new SubjectEvent(source ?? new ConverterSource(), @event), resolver, NullLogger.Instance);

    [Fact]
    public void WhenEventIsConverted_ThenEntryHasTimestampPathTypesAndCamelCasePayload()
    {
        // Arrange
        var source = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Hall/Button" };

        // Act
        var entry = Convert(new ConverterEvent(Moment, "x", 2), resolver, source);

        // Assert
        Assert.Equal(Moment, entry.Timestamp);
        Assert.Equal("/Hall/Button", entry.SubjectPath);
        Assert.Equal(nameof(ConverterSource), entry.SubjectType);
        Assert.Equal(nameof(ConverterEvent), entry.EventType);
        Assert.Equal("""{"name":"x","pressCount":2,"timestamp":"2026-12-09T10:00:00+00:00"}""", entry.Payload.GetRawText());
    }

    [Fact]
    public void WhenMemberIsEnum_ThenItIsWrittenAsName()
    {
        // Act
        var entry = Convert(new EnumEvent(Moment, ConverterButtonState.Release), null);

        // Assert
        Assert.Equal("Release", entry.Payload.GetProperty("state").GetString());
    }

    [Fact]
    public void WhenMemberIsDeclaredAsInterfaceAndHoldsSubject_ThenItIsWrittenAsPath()
    {
        // Arrange
        var device = new ConverterSource();
        var resolver = new FakePathResolver { [device] = "/Hall/Lamp" };

        // Act
        var entry = Convert(new DeviceEvent(Moment, device), resolver);

        // Assert
        Assert.Equal("/Hall/Lamp", entry.Payload.GetProperty("device").GetString());
        Assert.False(entry.Payload.TryGetProperty("label", out _));
        Assert.Equal(2, entry.Payload.EnumerateObject().Count());
    }

    [Fact]
    public void WhenSubjectMemberHasNoPath_ThenItIsWrittenAsNull()
    {
        // Act
        var entry = Convert(new DeviceEvent(Moment, new ConverterSource()), new FakePathResolver());

        // Assert
        Assert.Equal(JsonValueKind.Null, entry.Payload.GetProperty("device").ValueKind);
    }

    [Fact]
    public void WhenSubjectMemberIsNull_ThenItIsWrittenAsNull()
    {
        // Act
        var entry = Convert(new DeviceEvent(Moment, null), new FakePathResolver());

        // Assert
        Assert.Equal(JsonValueKind.Null, entry.Payload.GetProperty("device").ValueKind);
    }

    [Fact]
    public void WhenMemberIsSecret_ThenItIsOmitted()
    {
        // Act
        var entry = Convert(new SecretMemberEvent(Moment, "visible", "hidden"), null);

        // Assert
        Assert.False(entry.Payload.TryGetProperty("token", out _));
        Assert.Equal("visible", entry.Payload.GetProperty("name").GetString());
    }

    [Fact]
    public void WhenMemberValueHoldsSecret_ThenItIsOmitted()
    {
        // Act
        var entry = Convert(new NestedSecretEvent(Moment, "visible", new Credentials("user", "hidden")), null);

        // Assert
        Assert.False(entry.Payload.TryGetProperty("credentials", out _));
        Assert.Equal("visible", entry.Payload.GetProperty("name").GetString());
    }

    [Fact]
    public void WhenSourceHasNoPath_ThenSubjectPathIsNullAndSubjectTypeIsSet()
    {
        // Act
        var entry = Convert(new ConverterEvent(Moment, "x", 1), new FakePathResolver());

        // Assert
        Assert.Null(entry.SubjectPath);
        Assert.Equal(nameof(ConverterSource), entry.SubjectType);
    }

    [Fact]
    public void WhenResolverIsNull_ThenSubjectPathAndSubjectMembersAreNull()
    {
        // Act
        var entry = Convert(new DeviceEvent(Moment, new ConverterSource()), null);

        // Assert
        Assert.Null(entry.SubjectPath);
        Assert.Equal(JsonValueKind.Null, entry.Payload.GetProperty("device").ValueKind);
    }

    [Fact]
    public void WhenPayloadExceedsMaximumSize_ThenPayloadIsTruncatedPlaceholder()
    {
        // Arrange
        var name = new string('a', RecentEventConverter.MaximumPayloadSize);
        var fullJson = $$"""{"name":"{{name}}","pressCount":1,"timestamp":"2026-12-09T10:00:00+00:00"}""";

        // Act
        var entry = Convert(new ConverterEvent(Moment, name, 1), null);

        // Assert
        Assert.Equal($$"""{"$truncated":true,"size":{{Encoding.UTF8.GetByteCount(fullJson)}}}""", entry.Payload.GetRawText());
    }

    [Fact]
    public void WhenPayloadFailsToSerialize_ThenPayloadIsErrorPlaceholder()
    {
        // Act
        var entry = Convert(new ThrowingEvent(Moment), null);

        // Assert
        Assert.Equal("""{"$error":"System.InvalidOperationException"}""", entry.Payload.GetRawText());
    }

    [Fact]
    public void WhenNestedValueHoldsSubject_ThenItIsWrittenAsPath()
    {
        // Arrange
        var subject = new ConverterSource { Label = "visible" };
        var resolver = new FakePathResolver { [subject] = "/Hall/Lamp" };

        // Act
        var entry = Convert(new NestedSubjectEvent(Moment, new Wrapper(subject)), resolver);

        // Assert
        Assert.Equal(nameof(NestedSubjectEvent), entry.EventType);
        Assert.Equal("""{"subject":"/Hall/Lamp"}""", entry.Payload.GetProperty("wrapper").GetRawText());
    }

    [Fact]
    public void WhenCollectionHoldsSubjectsWithSecretMember_ThenTheyAreWrittenAsPathsWithoutSecret()
    {
        // Arrange
        var first = new SecretHolderSource { Label = "first", Password = "hunter2" };
        var second = new SecretHolderSource { Label = "second", Password = "hunter2" };
        var resolver = new FakePathResolver { [first] = "/Hall/First" };

        // Act
        var entry = Convert(new SecretHolderListEvent(Moment, [first, second]), resolver);

        // Assert
        Assert.Equal("""["/Hall/First",null]""", entry.Payload.GetProperty("holders").GetRawText());
        Assert.DoesNotContain("hunter2", entry.Payload.GetRawText());
    }

    [Fact]
    public void WhenConcreteNestedMemberHoldsSubjectWithSecretMember_ThenItIsWrittenAsPathWithoutSecret()
    {
        // Arrange
        var holder = new SecretHolderSource { Label = "x", Password = "hunter2" };
        var resolver = new FakePathResolver { [holder] = "/Hall/Holder" };

        // Act
        var entry = Convert(new SecretHolderWrapperEvent(Moment, new SecretHolderWrapper(holder)), resolver);

        // Assert
        Assert.Equal("""{"holder":"/Hall/Holder"}""", entry.Payload.GetProperty("wrapper").GetRawText());
    }

    [Fact]
    public void WhenCollectionIsDeclaredWithInterfaceAndHoldsSubject_ThenItIsWrittenAsPath()
    {
        // Arrange
        var device = new ConverterSource { Label = "visible" };
        var resolver = new FakePathResolver { [device] = "/Hall/Lamp" };

        // Act
        var entry = Convert(new DeviceListEvent(Moment, [device]), resolver);

        // Assert
        Assert.Equal("""["/Hall/Lamp"]""", entry.Payload.GetProperty("devices").GetRawText());
    }

    [Fact]
    public void WhenInterfaceTypedNestedMemberHoldsValueWithSecretMember_ThenTheSecretIsNotWritten()
    {
        // Act
        var entry = Convert(new NamedWrapperEvent(Moment, new NamedWrapper(new NamedCredentials("x", "hunter2"))), null);

        // Assert
        Assert.Equal("""{"inner":null}""", entry.Payload.GetProperty("wrapper").GetRawText());
        Assert.DoesNotContain("hunter2", entry.Payload.GetRawText());
    }

    [Fact]
    public void WhenValueHasNonAsciiOrHtmlSensitiveCharacters_ThenTheyAreNotEscaped()
    {
        // Arrange
        var source = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Küche/Button" };

        // Act
        var entry = Convert(new DeviceEvent(Moment, source), resolver);
        var named = Convert(new ConverterEvent(Moment, "Küche <Tom's>", 1), null);

        // Assert
        Assert.Contains("\"/Küche/Button\"", entry.Payload.GetRawText());
        Assert.Contains("\"Küche <Tom's>\"", named.Payload.GetRawText());
    }

    [Fact]
    public void WhenResolvingTheSourcePathFails_ThenEntryHasNoPath()
    {
        // Arrange
        var source = new ConverterSource();
        var resolver = new FakePathResolver();
        resolver.BrokenSubjects.Add(source);

        // Act
        var entry = Convert(new ConverterEvent(Moment, "x", 2), resolver, source);

        // Assert
        Assert.Null(entry.SubjectPath);
        Assert.Equal(nameof(ConverterEvent), entry.EventType);
        Assert.Equal(2, entry.Payload.GetProperty("pressCount").GetInt32());
    }

    private sealed class FakePathResolver : Dictionary<IInterceptorSubject, string>, ISubjectPathResolver
    {
        public HashSet<IInterceptorSubject> BrokenSubjects { get; } = [];

        public string? GetPath(IInterceptorSubject subject, PathStyle style)
        {
            if (BrokenSubjects.Contains(subject))
            {
                throw new InvalidOperationException("Path resolution failed");
            }

            return style == PathStyle.Canonical && TryGetValue(subject, out var path) ? path : null;
        }

        public IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style) => throw new NotSupportedException();

        public IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null) =>
            throw new NotSupportedException();
    }
}

public interface IConverterDevice
{
    string? Label { get; }
}

[InterceptorSubject]
public partial class ConverterSource : IConverterDevice
{
    public partial string? Label { get; set; }
}

public record ConverterEvent(DateTimeOffset Timestamp, string Name, int PressCount) : IEvent;

public enum ConverterButtonState
{
    Press,
    Release
}

public record EnumEvent(DateTimeOffset Timestamp, ConverterButtonState State) : IEvent;

public record DeviceEvent(DateTimeOffset Timestamp, IConverterDevice? Device) : IEvent;

public record SecretMemberEvent(DateTimeOffset Timestamp, string Name, [property: Configuration(IsSecret = true)] string Token) : IEvent;

public record Credentials(string User, [property: Configuration(IsSecret = true)] string Password);

public record NestedSecretEvent(DateTimeOffset Timestamp, string Name, Credentials Credentials) : IEvent;

public record Wrapper(IInterceptorSubject Subject);

public record NestedSubjectEvent(DateTimeOffset Timestamp, Wrapper Wrapper) : IEvent;

[InterceptorSubject]
public partial class SecretHolderSource
{
    public partial string? Label { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }
}

public record SecretHolderListEvent(DateTimeOffset Timestamp, List<SecretHolderSource> Holders) : IEvent;

public record SecretHolderWrapper(SecretHolderSource Holder);

public record SecretHolderWrapperEvent(DateTimeOffset Timestamp, SecretHolderWrapper Wrapper) : IEvent;

public interface INamed
{
    string Name { get; }
}

public record NamedCredentials(string Name, [property: Configuration(IsSecret = true)] string Password) : INamed;

public record NamedWrapper(INamed Inner);

public record NamedWrapperEvent(DateTimeOffset Timestamp, NamedWrapper Wrapper) : IEvent;

public record DeviceListEvent(DateTimeOffset Timestamp, IReadOnlyList<IConverterDevice> Devices) : IEvent;

public record ThrowingEvent(DateTimeOffset Timestamp) : IEvent
{
    public string Broken => throw new InvalidOperationException();
}
