using Namotion.Interceptor.Interceptors;

#region LoggingInterceptor
public class LoggingInterceptor : IWriteInterceptor
{
    public void WriteProperty<T>(
        ref PropertyWriteContext<T> context,
        WriteInterceptionDelegate<T> next)
    {
        var subject = context.Property.Subject.GetType().Name;
        var name = $"{subject}.{context.Property.Name}";
        Console.WriteLine($"{name,-24} = {context.NewValue}");
        next(ref context);
    }
}
#endregion
