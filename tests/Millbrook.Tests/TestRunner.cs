using System.Diagnostics;
using System.Reflection;

namespace Millbrook.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute { public bool Slow; }

public sealed class AssertException : Exception { public AssertException(string m) : base(m) { } }

public static class Assert
{
    public static void True(bool c, string msg) { if (!c) throw new AssertException(msg); }
    public static void Equal<T>(T a, T b, string msg) { if (!EqualityComparer<T>.Default.Equals(a, b)) throw new AssertException($"{msg}: expected {a}, got {b}"); }
    public static void False(bool c, string msg) { if (c) throw new AssertException(msg); }
    public static void NotNull(object? o, string msg) { if (o is null) throw new AssertException(msg); }
}

/// <summary>Tiny test runner (no NuGet needed). Usage: dotnet run -- [filter] [--slow]</summary>
public static class TestRunner
{
    public static int Run(string[] args)
    {
        bool slow = args.Contains("--slow");
        var filter = args.FirstOrDefault(a => !a.StartsWith("--"));
        var tests = typeof(TestRunner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Select(m => (m, attr: m.GetCustomAttribute<TestAttribute>()))
            .Where(x => x.attr != null && (slow || !x.attr.Slow || filter != null))
            .Where(x => filter == null || (x.m.DeclaringType!.Name + "." + x.m.Name).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        int pass = 0, fail = 0;
        foreach (var (m, _) in tests)
        {
            var name = m.DeclaringType!.Name + "." + m.Name;
            var sw = Stopwatch.StartNew();
            try { m.Invoke(null, null); pass++; Console.WriteLine($"PASS  {name}  ({sw.Elapsed.TotalSeconds:F1}s)"); }
            catch (TargetInvocationException e) { fail++; Console.WriteLine($"FAIL  {name}: {e.InnerException?.Message}\n{e.InnerException?.StackTrace}"); }
        }
        Console.WriteLine($"\n{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }
}
