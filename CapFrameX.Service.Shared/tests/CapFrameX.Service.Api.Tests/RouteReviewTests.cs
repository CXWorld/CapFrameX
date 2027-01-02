using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using CapFrameX.Service.Api.Controllers;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The review of the routes (<c>dev-plans/CapFrameX_2.0_Route_Review.md</c>; Windows service plan 4, rule 8): every route is in it, and everything a
/// client can put into one that is a text, an id or a number of a process.
/// </summary>
/// <remarks>
/// On Windows whoever has the token has an administrator at the other end. So a new route, or a new field of an old one, is first
/// asked what it lets a program of the user do that it could not do itself. The answer goes into the table, and this test into green.
/// </remarks>
public sealed partial class RouteReviewTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>
{
    private static readonly string Repository = FindRepository();

    internal static readonly string Review = File.ReadAllText(Path.Combine(Repository, "dev-plans", "CapFrameX_2.0_Route_Review.md")).ReplaceLineEndings("\n");

    [GeneratedRegex(@"^\| `(GET|POST|PUT|PATCH|DELETE) (/api/[^`]*)` \|(.+)\|$", RegexOptions.Multiline)]
    private static partial Regex RouteRow();

    [GeneratedRegex(@"^\| ((?:`[A-Za-z]+\.[A-Za-z]+`(?:, )?)+) \|(.+)\|$", RegexOptions.Multiline)]
    private static partial Regex InputRow();

    /// <summary>Every route the hosts map, with its method.</summary>
    internal static IEnumerable<(string Method, string Pattern, ControllerActionDescriptor Action)> RoutesOf(IServiceProvider services) =>
        from endpoint in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        let action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()
        from method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"]
        select (method, "/" + endpoint.RoutePattern.RawText!.TrimStart('/'), action);

    [Fact]
    public void Every_route_is_in_the_review_and_nothing_else()
    {
        var served = RoutesOf(factory.Services).Select(route => $"{route.Method} {route.Pattern}").Order(StringComparer.Ordinal).ToArray();
        var reviewed = RouteRow().Matches(Review).Select(row => $"{row.Groups[1].Value} {row.Groups[2].Value}").Order(StringComparer.Ordinal).ToArray();

        Assert.True(served.Length > 70, "the routes were not found");
        Assert.Equal(reviewed.Distinct(), reviewed);
        Assert.True(served.Except(reviewed).ToArray() is [], "Not in the review: " + string.Join(", ", served.Except(reviewed)));
        Assert.True(reviewed.Except(served).ToArray() is [], "In the review and not there: " + string.Join(", ", reviewed.Except(served)));
    }

    [Fact]
    public void Every_row_says_what_the_route_does_and_which_rules_hold()
    {
        foreach (Match row in RouteRow().Matches(Review))
        {
            var cells = row.Groups[3].Value.Split(" | ").Select(cell => cell.Trim()).ToArray();

            Assert.True(cells.Length == 3 && cells.All(cell => cell.Length > 0), $"'{row.Value}' has not three cells after the route.");
            Assert.Matches("^[1-9](, [1-9])*$", cells[2]);
        }
    }

    [Fact]
    public void Every_input_that_can_name_something_is_in_the_review_and_nothing_else()
    {
        var taken = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var (_, _, action) in RoutesOf(factory.Services))
        {
            foreach (var parameter in action.MethodInfo.GetParameters().Where(parameter => IsFromTheClient(parameter)))
            {
                Collect($"{action.ControllerTypeInfo.Name.Replace("Controller", string.Empty, StringComparison.Ordinal)}.{parameter.Name}", parameter.ParameterType, taken);
            }
        }

        var reviewed = InputRow().Matches(Review)
            .SelectMany(row => row.Groups[1].Value.Split(", "))
            .Select(name => name.Trim('`'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(taken.Count > 60, "the inputs were not found");
        Assert.Equal(reviewed.Distinct(), reviewed);
        Assert.True(taken.Except(reviewed).ToArray() is [], "Not in the review: " + string.Join(", ", taken.Except(reviewed)));
        Assert.True(reviewed.Except(taken).ToArray() is [], "In the review and not there: " + string.Join(", ", reviewed.Except(taken)));
    }

    private static bool IsFromTheClient(ParameterInfo parameter) =>
        parameter.ParameterType != typeof(CancellationToken)
        && parameter.GetCustomAttributes().OfType<IBindingSourceMetadata>().All(source => source.BindingSource != BindingSource.Services);

    /// <summary>Texts, ids, lists of them and whole documents. Numbers, dates and switches name nothing, but for a process.</summary>
    private static void Collect(string name, Type type, SortedSet<string> found)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type == typeof(string) || type == typeof(Guid) || type == typeof(JsonElement) || name.EndsWith("ProcessId", StringComparison.OrdinalIgnoreCase))
        {
            found.Add(name);

            return;
        }

        if (type.IsPrimitive || type.IsEnum || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(decimal))
        {
            return;
        }

        if (type.IsArray)
        {
            Collect(name, type.GetElementType()!, found);

            return;
        }

        if (type.IsGenericType)
        {
            // Lists and dictionaries; the names of a dictionary are texts of the client's too.
            foreach (var part in type.GetGenericArguments())
            {
                Collect(name, part, found);
            }

            return;
        }

        Assert.True(type.Assembly == typeof(Contracts.App.AppVersionDto).Assembly, $"{name} is a {type}, which this test does not know.");

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.CanWrite))
        {
            Collect($"{type.Name}.{property.Name}", property.PropertyType, found);
        }
    }

    [Theory]
    [InlineData("CapFrameX.Service.Windows/src/CapFrameX.Service.Windows/Program.cs")]
    [InlineData("CapFrameX.Service.Linux/src/CapFrameX.Service.Linux/Program.cs")]
    public void A_host_adds_no_route_of_its_own_and_listens_at_one_address(string program)
    {
        // What it added would be neither in the review nor behind the guard's tests.
        var code = File.ReadAllText(Path.Combine(Repository, program));

        Assert.Equal(["app.MapCapFrameXApi("], Regex.Matches(code, @"\bapp\.(?:Map|Use|Run\()\w*\(").Select(call => call.Value));
        Assert.Equal(["options.Listen(IPAddress.Loopback, port)"], Regex.Matches(code, @"\boptions\.Listen[^;]*(?=\);)").Select(call => call.Value));
        Assert.DoesNotContain("UseUrls", code);
        Assert.Contains("UserFiles.UseAccess(access);", code);
        Assert.Contains("FrontendDevPort = CapFrameXApiOptions.DevPortOf(installation)", code);
    }

    private static string FindRepository()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (Directory.Exists(Path.Combine(folder.FullName, "dev-plans")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("No dev-plans above the tests.");
    }

    [Fact]
    public void The_controllers_are_all_there()
    {
        var controllers = typeof(AppController).Assembly.GetTypes().Where(type => type.Name.EndsWith("Controller", StringComparison.Ordinal)).ToArray();

        Assert.Equal(controllers.Order(TypeNames), RoutesOf(factory.Services).Select(route => (Type)route.Action.ControllerTypeInfo).Distinct().Order(TypeNames));
    }

    private static readonly Comparer<Type> TypeNames = Comparer<Type>.Create((one, other) => string.CompareOrdinal(one.Name, other.Name));
}
