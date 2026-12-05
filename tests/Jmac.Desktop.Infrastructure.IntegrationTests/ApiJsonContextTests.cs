using System.Reflection;
using Refit;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The desktop reads the API's JSON only through the source-generated context: a request or answer type missing there
/// fails at run time (the answer cannot be read), so every type of every Refit client must be in it.
/// </summary>
public sealed class ApiJsonContextTests
{
    public static TheoryData<string> RefitMethods() =>
        [.. ClientMethods().Select(method => $"{method.DeclaringType!.Name}.{method.Name}")];

    [Theory]
    [MemberData(nameof(RefitMethods))]
    public void Every_request_and_answer_of_the_API_clients_can_be_read(string name)
    {
        var method = ClientMethods().Single(candidate => $"{candidate.DeclaringType!.Name}.{candidate.Name}" == name);
        var types = method.GetParameters()
            .Where(parameter => parameter.GetCustomAttribute<BodyAttribute>() is not null)
            .Select(parameter => parameter.ParameterType)
            .Append(AnswerType(method.ReturnType))
            .OfType<Type>()
            .Where(IsJson)
            .ToList();

        var missing = types.Where(type => JmacApiJsonContext.Default.GetTypeInfo(type) is null).Select(type => type.Name).ToList();

        Assert.True(missing.Count == 0, $"{name}: not in JmacApiJsonContext: {string.Join(", ", missing)}");
    }

    [Fact]
    public void The_clients_are_found()
    {
        Assert.Contains(ClientMethods(), method => method.Name == nameof(Ai.ILocalAiSettingsApi.GetModelsAsync));
    }

    private static IEnumerable<MethodInfo> ClientMethods() =>
        typeof(JmacApiJsonContext).Assembly.GetTypes()
            .Where(type => type.IsInterface)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetCustomAttribute<HttpMethodAttribute>() is not null)
            .OrderBy(method => method.DeclaringType!.Name, StringComparer.Ordinal)
            .ThenBy(method => method.Name, StringComparer.Ordinal);

    /// <summary>T of <c>Task&lt;T&gt;</c> or <c>Task&lt;ApiResponse&lt;T&gt;&gt;</c>; null for an answer without a body.</summary>
    private static Type? AnswerType(Type returnType)
    {
        if (!returnType.IsGenericType || returnType.GetGenericTypeDefinition() != typeof(Task<>))
        {
            return null;
        }

        var answer = returnType.GetGenericArguments()[0];
        return answer.IsGenericType && (answer.GetGenericTypeDefinition() == typeof(ApiResponse<>) || answer.GetGenericTypeDefinition() == typeof(IApiResponse<>))
            ? answer.GetGenericArguments()[0]
            : answer;
    }

    /// <summary>Bodies Refit sends or returns as they are, without JSON.</summary>
    private static bool IsJson(Type type) =>
        type != typeof(string)
        && !typeof(HttpContent).IsAssignableFrom(type)
        && !typeof(HttpResponseMessage).IsAssignableFrom(type)
        && !typeof(Stream).IsAssignableFrom(type)
        && !typeof(IApiResponse).IsAssignableFrom(type);
}
