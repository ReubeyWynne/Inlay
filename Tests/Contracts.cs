using CsCheck;
using Inlay;
using System.Reflection;

public class Contracts
{
    static string Library => Path.Combine(AppContext.BaseDirectory, "inspection", "Buffer.dll");

    [Test]
    public void ProductionIsolation()
    {
        var dll = System.Reflection.Assembly.LoadFile(Library);
        var types = dll.GetTypes();
        if (types.Length != 1 || types[0].FullName != "Hyper.HtmlBuffer")
            throw new Exception(string.Join(", ", types.Select(t => t.FullName)));
        foreach (var reference in dll.GetReferencedAssemblies())
            if (!reference.Name!.StartsWith("System."))
                throw new Exception($"Unexpected dependency {reference}");
        foreach (var method in types[0].GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public |
                     BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
            if (method.Name is not ("get_Length" or "get_Written" or "Append" or "AppendUtf8"
                or "ToArray" or "ToString" or "Reserve" or "Dispose"))
                throw new Exception($"Unexpected method {method}");
    }

    [Test]
    public void ConsumerBoundary()
    {
        var consumer = new Consumer("using Hyper; using System.Collections.Generic;", Library);
        consumer.Rejects("CS0122", "HtmlBuffer buffer;");
        consumer.Compiles("var xs = new List<int>();");
        consumer.Infers<List<int>>("new List<int>()");
        consumer.Rejects("CS0029", "string s = 123;");
    }
}

public sealed class Capacity : IGenerator<int>
{
    public static Gen<int> Generate() => Gen.Int[1, 64];
}

public class Budget
{
    int calls;

    [Test, Inlay.Property(Iterations = 37)]
    public void Bounded([From<int, Capacity>] int capacity)
    {
        if (capacity is < 1 or > 64) throw new Exception("Generator out of range");
        calls++;
    }

    [After(Test)]
    public void Count()
    {
        if (calls != 37) throw new Exception($"Expected 37 calls, got {calls}");
    }
}
