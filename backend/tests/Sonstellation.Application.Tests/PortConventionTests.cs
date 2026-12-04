using System.Reflection;
using Sonstellation.Application.Ports;

namespace Sonstellation.Application.Tests;

// Conventions every port follows, so adapters stay swappable (ADR 0001) and every I/O call can be cancelled (NFR-04 timeouts).
public sealed class PortConventionTests
{
    private static readonly Type[] Ports = typeof(IGraphReadModel).Assembly.GetTypes()
        .Where(t => t.IsInterface && t.Namespace == typeof(IGraphReadModel).Namespace).ToArray();

    public static TheoryData<string> AsyncMethods()
    {
        var data = new TheoryData<string>();
        foreach (var m in Ports.SelectMany(p => p.GetMethods()).Where(IsAsync)) data.Add($"{m.DeclaringType!.Name}.{m.Name}");
        return data;
    }

    [Fact]
    public void There_are_ports_to_check() => Assert.NotEmpty(Ports);

    [Theory]
    [MemberData(nameof(AsyncMethods))]
    public void Async_port_methods_end_in_Async_and_take_a_cancellation_token_last(string method)
    {
        var info = Ports.SelectMany(p => p.GetMethods()).Single(m => $"{m.DeclaringType!.Name}.{m.Name}" == method);
        var parameters = info.GetParameters();

        Assert.EndsWith("Async", info.Name, StringComparison.Ordinal);
        Assert.Equal(typeof(CancellationToken), parameters[^1].ParameterType);
    }

    private static bool IsAsync(MethodInfo m) => typeof(Task).IsAssignableFrom(m.ReturnType)
        || (m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
}
