using System.Reflection;
using System.Text.Json;

// Socket-free fallback for this repository's parameterless Fact / InlineData Theory
// tests. This is deliberately not a general xUnit runner (no fixture lifecycle,
// data discoverers, collection parallelism, timeout or IDE integration).
var results = new List<object>();
var failed = 0;
var passed = 0;
foreach (var type in typeof(NootBook.Tests.Domain.TimeRangeTests).Assembly.GetTypes().Where(t => t.IsClass && t.IsPublic).OrderBy(t => t.Name))
    foreach (var method in type.GetMethods().OrderBy(m => m.Name))
    {
        var attributes = method.GetCustomAttributesData();
        var fact = attributes.FirstOrDefault(a => a.AttributeType.FullName is "Xunit.FactAttribute" or "Xunit.TheoryAttribute");
        if (fact is null)
            continue;
        var isMedia = type.GetCustomAttributesData().Concat(attributes).Any(a => a.AttributeType.FullName == "Xunit.TraitAttribute" &&
            a.ConstructorArguments.Count == 2 && (string?)a.ConstructorArguments[0].Value == "Category" && (string?)a.ConstructorArguments[1].Value == "Media");
        if (args.Contains("--no-media") && isMedia)
            continue;
        var inline = attributes.Where(a => a.AttributeType.FullName == "Xunit.InlineDataAttribute").ToArray();
        var cases = inline.Length == 0 ? new[] { Array.Empty<object?>() } : inline.Select(a =>
            ((IEnumerable<CustomAttributeTypedArgument>)a.ConstructorArguments[0].Value!).Select(x => x.Value).ToArray()).ToArray();
        foreach (var parameters in cases)
        {
            var name = $"{type.Name}.{method.Name}({string.Join(',', parameters)})";
            object? instance = null;
            Exception? failure = null;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (fact.NamedArguments.Any(a => a.MemberName == "Skip" && a.TypedValue.Value is not null))
                    throw new NotSupportedException("OfflineRunner does not support Skip; use the normal xUnit runner.");
                if (fact.AttributeType.FullName == "Xunit.TheoryAttribute" && inline.Length == 0)
                    throw new NotSupportedException("OfflineRunner supports InlineData only.");
                instance = Activator.CreateInstance(type);
                var result = method.Invoke(instance, parameters);
                if (result is Task task)
                    await task;
                else if (result is ValueTask valueTask)
                    await valueTask;
            }
            catch (Exception e) { failure = e is TargetInvocationException { InnerException: { } inner } ? inner : e; }
            finally
            {
                try
                {
                    if (instance is IAsyncDisposable asyncDisposable)
                        await asyncDisposable.DisposeAsync();
                    else if (instance is IDisposable disposable)
                        disposable.Dispose();
                }
                catch (Exception e) { failure ??= e; }
            }
            if (failure is null)
            { passed++; Console.WriteLine($"PASS {name}"); }
            else
            { failed++; Console.Error.WriteLine($"FAIL {name}\n{failure}"); }
            results.Add(new { name, passed = failure is null, durationMs = timer.ElapsedMilliseconds, error = failure?.ToString() });
        }
    }
Console.WriteLine($"OfflineRunner: {passed} passed, {failed} failed. This does not report a dotnet test result.");
var reportIndex = Array.IndexOf(args, "--report");
if (reportIndex >= 0)
{
    if (reportIndex + 1 >= args.Length)
        throw new ArgumentException("Missing --report path.");
    var path = Path.GetFullPath(args[reportIndex + 1]);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { runner = "NootBook socket-free subset runner", passed, failed, results }, new JsonSerializerOptions { WriteIndented = true }));
}
return failed == 0 && passed > 0 ? 0 : 1;
