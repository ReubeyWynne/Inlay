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

public abstract class FromAttribute(Type provider) : Attribute
{
    internal Type Provider => provider;
}

[AttributeUsage(AttributeTargets.Parameter)]
public sealed class FromAttribute<TProvider>() : FromAttribute(typeof(TProvider));

public sealed class Utf16 : IGenerator<string>
{
    public static Gen<string> Generate() => Gen.String[Gen.Char[char.MinValue, char.MaxValue]];
}

public sealed class Ascii : IGenerator<string>
{
    public static Gen<string> Generate() => Gen.String[Gen.Char['\0', '\x7f']];
}

public sealed class AlphaNumeric : IGenerator<string>
{
    public static Gen<string> Generate() => Gen.String.AlphaNumeric;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class ForAllAttribute : Attribute, ITestRegisteredEventReceiver, IDataSourceAttribute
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

    static Gen<object> Custom<T, TProvider>() where TProvider : IGenerator<T> =>
        TProvider.Generate().Select(x => (object)x!);

    static Gen<object> Box<T>(Gen<T> generator) => generator.Select(x => (object)x!);

    static Gen<object> Resolve(Type type, Type? provider = null)
    {
        var contract = typeof(IGenerator<>).MakeGenericType(type);
        if (provider == null && contract.IsAssignableFrom(type)) provider = type;
        if (provider != null)
        {
            if (!contract.IsAssignableFrom(provider))
                throw new ArgumentException($"{provider} must implement IGenerator<{type}>");
            return (Gen<object>)typeof(ForAllAttribute).GetMethod(nameof(Custom), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(type, provider).Invoke(null, null)!;
        }
        if (type == typeof(bool)) return Box(Gen.Bool);
        if (type == typeof(byte)) return Box(Gen.Byte);
        if (type == typeof(sbyte)) return Box(Gen.SByte);
        if (type == typeof(short)) return Box(Gen.Short);
        if (type == typeof(ushort)) return Box(Gen.UShort);
        if (type == typeof(int)) return Box(Gen.Int);
        if (type == typeof(uint)) return Box(Gen.UInt);
        if (type == typeof(long)) return Box(Gen.Long);
        if (type == typeof(ulong)) return Box(Gen.ULong);
        if (type == typeof(Int128)) return Box(Gen.Int128);
        if (type == typeof(UInt128)) return Box(Gen.UInt128);
        if (type == typeof(float)) return Box(Gen.Float);
        if (type == typeof(double)) return Box(Gen.Double);
        if (type == typeof(decimal)) return Box(Gen.Decimal);
        if (type == typeof(Guid)) return Box(Gen.Guid);
        if (type == typeof(char)) return Box(Gen.Char);
        if (type == typeof(string)) return Box(Gen.String);
        if (type.IsEnum) return Gen.OneOf<object>(Enum.GetValues(type).Cast<object>().ToArray());
        if (Nullable.GetUnderlyingType(type) is { } inner)
            return Gen.Select(Gen.Bool, Resolve(inner)).Select((present, value) => present ? value : null!);
        if (type.IsSZArray || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            var element = type.GetElementType() ?? type.GenericTypeArguments[0];
            return Resolve(element).Array.Select(items =>
            {
                var array = Array.CreateInstance(element, items.Length);
                Array.Copy(items, array, items.Length);
                return type.IsArray ? (object)array : Activator.CreateInstance(type, new object[] { array })!;
            });
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition().FullName!.StartsWith("System.ValueTuple`"))
            return Rows(type.GenericTypeArguments.Select(t => Resolve(t))).Select(items => Activator.CreateInstance(type, items)!);
        throw new NotSupportedException($"Supply a generator for {type}");
    }

    static Gen<object[]> Rows(IEnumerable<Gen<object>> generators) =>
        generators.Select(g => g.Select(x => new[] { x }))
            .Aggregate((a,b) => Gen.Select(a,b).Select((left,right) => left.Concat(right).ToArray()));

    sealed class Executor(TestDetails details, ForAllAttribute options) : ITestExecutor
    {
        public ValueTask ExecuteTest(TestContext context, Func<ValueTask> action)
        {
            var target = details.ClassInstance!;
            var method = target.GetType().GetMethod(details.MethodName,
                details.MethodMetadata.Parameters.Select(p => p.Type).ToArray())!;
            var result = method.ReturnType;
            if (result == typeof(void) && method.IsDefined(typeof(AsyncStateMachineAttribute)) ||
                result != typeof(void) && result != typeof(bool) && result != typeof(Task) && result != typeof(Task<bool>))
                throw new NotSupportedException("Use void, bool, Task or Task<bool>. Async void is unsupported.");
            if (options.Iterations < 1) throw new ArgumentOutOfRangeException(nameof(Iterations));
            var parameters = method.GetParameters();
            if (parameters.Length == 0) throw new ArgumentException("A property needs an input.");
            var inputs = Rows(parameters.Select(p => Resolve(p.ParameterType, p.GetCustomAttribute<FromAttribute>()?.Provider)));
            var iterations = options.Replay == null ? options.Iterations : 1;
            object? Invoke(object[] row) => method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, row, null);
            if (result == typeof(Task<bool>))
                return new ValueTask(inputs.SampleAsync((Func<object[], Task<bool>>)(row => (Task<bool>)Invoke(row)!), iter: iterations, seed: options.Replay, threads: 1));
            if (result == typeof(Task))
                return new ValueTask(inputs.SampleAsync(row => (Task)Invoke(row)!, iter: iterations, seed: options.Replay, threads: 1));
            inputs.Sample((Func<object[], bool>)(row => Invoke(row) is not false), iter: iterations, seed: options.Replay, threads: 1);
            return ValueTask.CompletedTask;
        }
    }
}
