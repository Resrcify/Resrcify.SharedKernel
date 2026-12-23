using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Resrcify.SharedKernel.Web.ComponentTests.Library;
using Resrcify.SharedKernel.Web.ComponentTests.SignIn;
using Resrcify.SharedKernel.Web.Extensions;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.ComponentTests.Authentication;

/// <summary>A shop that calls the library as itself, with a login from the same sign-in service.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class ServiceAccountTests
    : IDisposable
{
    // Every character the form encoding has to take care of.
    private const string ClientId = "shop:till 7";

    private const string Secret = "p%ss:w+rd å";

    private const string LibraryClient = "library";

    private readonly SignInService _signIn = new();

    [Fact]
    public async Task ACallToTheLibrary_ShouldGetInWithThePermissionsOfTheShop()
    {
        _signIn.AddClient(ClientId, Secret, "books.read");
        await using var library = await LibraryApp.StartAsync(_signIn);
        await using var shop = Shop(library);

        using var allowed = await CallAsync(shop, "/books/7");
        using var refused = await CallAsync(shop, "/members");

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        _signIn.TokenRequests.ShouldBe(1);
    }

    [Fact]
    public async Task WithoutALogin_TheCallShouldNotBeSent_UnlessItMayGoWithout()
    {
        await using var library = await LibraryApp.StartAsync(_signIn, LibraryApp.OnlyCounting());
        await using var strict = Shop(library);
        await using var lenient = Shop(library, new() { ["ServiceAccount:SendWithoutToken"] = "true" });

        using var notSent = await CallAsync(strict, "/books/7");
        using var sent = await CallAsync(lenient, "/books/7");

        notSent.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        sent.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task NeitherTheSecretNorTheToken_ShouldBeInTheLog()
    {
        _signIn.AddClient(ClientId, Secret, "books.read");
        await using var library = await LibraryApp.StartAsync(_signIn);
        var log = new FakeLogCollector();
        await using var shop = Shop(library, log: log);
        await using var stranger = Shop(library, new() { ["ServiceAccount:ClientId"] = "stranger" }, log);

        using var allowed = await CallAsync(shop, "/books/7");
        using var refused = await CallAsync(stranger, "/books/7");

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        refused.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var written = string.Join('\n', log.GetSnapshot().Select(Everything));
        written.ShouldContain("The sign-in service gave the service account stranger no token: 401 invalid_client");
        written.ShouldNotContain(Secret);
        written.ShouldNotContain(WebUtility.UrlEncode(Secret));
        written.ShouldNotContain("Basic ");
        written.ShouldNotContain("Bearer ey");
    }

    public void Dispose()
        => _signIn.Dispose();

    private ServiceProvider Shop(
        WebApplication library,
        Dictionary<string, string?>? settings = null,
        FakeLogCollector? log = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceAccount:TokenUrl"] = SignInService.TokenUrl.ToString(),
                ["ServiceAccount:ClientId"] = ClientId,
                ["ServiceAccount:ClientSecret"] = Secret,
            })
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);
            if (log is not null)
                logging.AddProvider(new FakeLoggerProvider(log));
        });
        services
            .AddServiceAccountTokens(configuration)
            .ConfigurePrimaryHttpMessageHandler(() => new Undisposed(_signIn));
        services
            .AddHttpClient(LibraryClient, client => client.BaseAddress = new Uri("http://library.test"))
            .ConfigurePrimaryHttpMessageHandler(library.GetTestServer().CreateHandler)
            .AddServiceAccountToken();
        return services.BuildServiceProvider();
    }

    private static Task<HttpResponseMessage> CallAsync(
        ServiceProvider shop,
        string path)
        => shop
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(LibraryClient)
            .GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

    private static string Everything(FakeLogRecord entry)
        => $"{entry.Message} {entry.Exception} {string.Join(' ', (entry.StructuredState ?? []).Select(pair => pair.Value))}";

    // The sign-in service outlives the shops' clients.
    private sealed class Undisposed(HttpMessageHandler inner)
        : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => _inner.SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
