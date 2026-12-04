using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;

namespace Orbit.Ai.Harness;

public sealed record HarnessContext(IServiceProvider Sp, AiPrincipal Student, AiPrincipal Teacher, AiPrincipal Admin, string StorePath, Cli Cli)
{
    public T Get<T>() where T : notnull => Sp.GetRequiredService<T>();
}
