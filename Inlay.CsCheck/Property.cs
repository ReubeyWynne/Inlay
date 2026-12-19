using CsCheck;
using TUnit.Core;
using TUnit.Core.Interfaces;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Inlay;

public interface IGenerator<T>
{
    static abstract Gen<T> Generate();
}

public abstract class FromAttribute : Attribute
{
    internal abstract Gen<object> Create(Type type);
}

[AttributeUsage(AttributeTargets.Parameter)]
public sealed class FromAttribute<T, TProvider> : FromAttribute where TProvider : IGenerator<T>
{
    internal override Gen<object> Create(Type type) => type == typeof(T)
        ? TProvider.Generate().Select(x => (object)x!)
        : throw new InvalidOperationException($"Generator must produce {type}");
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class PropertyAttribute : Attribute, ITestRegisteredEventReceiver, IDataSourceAttribute
{
    public int Iterations { get; set; } = 100;
    public string? Replay { get; set; }
    public int Order => 0;
    public bool SkipIfEmpty { get; set; }
    public bool DeferEnumeration { get; set; }

    public async IAsyncEnumerable<Func<Task<object?[]?>>> GetDataRowsAsync(DataGeneratorMetadata metadata)
    {
        await Task.CompletedTask;
        yield return () => Task.FromResult<object?[]?>(metadata.TestInformation!.Parameters.Select(m =>
            m.Type.IsValueType ? Activator.CreateInstance(m.Type) : null).ToArray());
    }

    public ValueTask OnTestRegistered(TestRegisteredContext context)
    {
        context.SetTestExecutor(new Executor(context.TestDetails, this));
        return ValueTask.CompletedTask;
    }

    static Gen<object> Generator(ParameterInfo p)
    {
        if (p.GetCustomAttribute<FromAttribute>() is {} custom) return custom.Create(p.ParameterType);
        var type = p.ParameterType;
        if (type == typeof(byte[])) return Gen.Byte.Array.Select(x => (object)x);
        if (type == typeof(int)) return Gen.Int.Select(x => (object)x);
        if (type == typeof(byte)) return Gen.Byte.Select(x => (object)x);
        if (type == typeof(string)) return Gen.String.Select(x => (object)x);
        throw new NotSupportedException($"Supply a generator for {p.Name} ({type})");
    }

    sealed class Executor(TestDetails details, PropertyAttribute options) : ITestExecutor
    {
        public ValueTask ExecuteTest(TestContext context, Func<ValueTask> action)
        {
            var target = details.ClassInstance!;
            var method = target.GetType().GetMethod(details.MethodName,
                details.MethodMetadata.Parameters.Select(p => p.Type).ToArray())!;
            if (method.ReturnType != typeof(void) || method.IsDefined(typeof(AsyncStateMachineAttribute)))
                throw new NotSupportedException("Properties require synchronous void methods");
            if (options.Iterations < 1) throw new ArgumentOutOfRangeException(nameof(Iterations));
            var parameters = method.GetParameters();
            var inputs = parameters.Select(Generator).Select(g => g.Select(x => new[] { x }))
                .Aggregate((a,b) => Gen.Select(a,b).Select((left,right) => left.Concat(right).ToArray()));
            inputs.Sample(row => {
                method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, row, null);
            }, iter: options.Replay == null ? options.Iterations : 1, seed: options.Replay, threads: 1);
            return ValueTask.CompletedTask;
        }
    }
}
