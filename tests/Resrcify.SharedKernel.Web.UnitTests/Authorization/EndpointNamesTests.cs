using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Resrcify.SharedKernel.Web.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointNamesTests
{
    [Theory]
    [InlineData("/books/{id}", "GET /books/{id}", "GET")]
    [InlineData("books/{id:guid}", "GET,HEAD /books/{id:guid}", "HEAD", "GET")]
    [InlineData("/files/{**path}", "ANY /files/{**path}")]
    [InlineData("", "GET /", "GET")]
    public void ARoute_ShouldBeCalledByItsMethodsAndPattern(
        string pattern,
        string name,
        params string[] methods)
        => EndpointNames.Of(Route(pattern, methods)).ShouldBe(name);

    [Fact]
    public void AnythingElse_ShouldBeCalledByItsDisplayName()
        => EndpointNames.Of(new Endpoint(null, null, "something else")).ShouldBe("something else");

    private static RouteEndpoint Route(
        string pattern,
        string[] methods)
        => new(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse(pattern),
            0,
            methods.Length == 0 ? null : new EndpointMetadataCollection(new HttpMethodMetadata(methods)),
            "display name");
}
