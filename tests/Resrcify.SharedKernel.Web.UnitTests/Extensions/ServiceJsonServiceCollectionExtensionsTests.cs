using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Web.Endpoints;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ServiceJsonServiceCollectionExtensionsTests
{
    [Fact]
    public void AddServiceJson_ShouldSetTheServiceJson_OnTheEndpointsOptions()
    {
        var json = OptionsOf(new ServiceCollection().AddServiceJson());

        json.PropertyNamingPolicy.ShouldBe(JsonNamingPolicy.CamelCase);
        json.PropertyNameCaseInsensitive.ShouldBeTrue();
        json.NumberHandling.ShouldBe(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals);
        json.AllowTrailingCommas.ShouldBeTrue();
    }

    [Fact]
    public void AddServiceJson_ShouldRunTheHook_AfterTheServiceJson()
    {
        var json = OptionsOf(new ServiceCollection().AddServiceJson(options =>
        {
            options.Converters.Add(new JsonStringEnumConverter());
            options.PropertyNameCaseInsensitive = false;
        }));

        json.Converters.OfType<JsonStringEnumConverter>().ShouldHaveSingleItem();
        json.PropertyNameCaseInsensitive.ShouldBeFalse();
    }

    [Fact]
    public void Configure_ShouldKeepTheConvertersThere_AndChangeNothingTheSecondTime()
    {
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };

        var twice = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };

        ServiceJson.Configure(options);
        ServiceJson.Configure(twice);
        ServiceJson.Configure(twice);

        twice.Converters.ShouldHaveSingleItem();
        var once = JsonSerializer.Serialize(new Reading(Light.Green, 1.5), options);
        JsonSerializer.Serialize(new Reading(Light.Green, 1.5), twice).ShouldBe(once);
        once.ShouldBe("""{"light":"Green","value":1.5}""");
    }

    [Fact]
    public async Task AnEndpoint_ShouldReadAndWriteTheServiceJson()
    {
        await using var app = await TestHosts.StartAsync(
            services => services.AddServiceJson(json => json.Converters.Add(new JsonStringEnumConverter())),
            app => app.MapPost("/readings", (Reading reading) => TypedResults.Ok(reading)));
        using var body = new StringContent("""{ "LIGHT": "Green", "value": "NaN", }""", Encoding.UTF8, "application/json");

        using var response = await app.GetTestClient().PostAsync(
            new Uri("/readings", UriKind.Relative),
            body,
            TestContext.Current.CancellationToken);

        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("""{"light":"Green","value":"NaN"}""");
    }

    private static JsonSerializerOptions OptionsOf(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
    }

    internal enum Light
    {
        Red,
        Green,
    }

    internal sealed record Reading(Light Light, double Value);
}
