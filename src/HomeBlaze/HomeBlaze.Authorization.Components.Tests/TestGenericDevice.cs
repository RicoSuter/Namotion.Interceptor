using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authorization.Components.Tests;

/// <summary>
/// A generic subject abstraction, whose constructed full name no rule can name.
/// </summary>
/// <typeparam name="TValue">The type of the value.</typeparam>
[SubjectAbstraction]
public interface ITestGenericAbstraction<TValue>;

/// <summary>
/// A subject implementing a generic subject abstraction.
/// </summary>
[InterceptorSubject]
public partial class TestGenericDevice : ITestGenericAbstraction<int>;
