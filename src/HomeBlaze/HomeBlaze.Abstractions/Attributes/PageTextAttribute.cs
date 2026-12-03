namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Marks an <see cref="OperationAttribute">operation</see> that rewrites the text of a page, such as the operations
/// through which agents change a Markdown page. Authorization gives it the member tag <c>page-text</c> in place of
/// <c>operation</c>, so a role allows it only with a rule on that tag. Read from the method itself, not from an interface
/// method it implements or a method it overrides.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PageTextAttribute : Attribute;
