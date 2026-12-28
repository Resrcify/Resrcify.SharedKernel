using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Web.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointAuthorizationReportTests
{
    private readonly FakeLogger<EndpointAuthorizationReport> _logger = new();

    [Fact]
    public void TheFirstOfItsKind_ShouldBeAWarning_AndTheSameAgainDebug()
    {
        var report = Report();

        report.Counted("GET /report/a", "not_signed_in", Caller("client_id", "stock-app"));
        report.Counted("GET /report/a", "not_signed_in", Caller("client_id", "stock-app"));
        report.Counted("GET /report/a", "not_signed_in", Caller("client_id", "till-app"));
        report.Counted("GET /report/b", "not_signed_in", Caller("client_id", "stock-app"));

        _logger.Collector.GetSnapshot().Select(entry => entry.Level).ShouldBe(
            [LogLevel.Warning, LogLevel.Debug, LogLevel.Warning, LogLevel.Warning]);
        _logger.Collector.GetSnapshot()[0].Message.ShouldBe(
            "GET /report/a let a caller through that it would refuse (not_signed_in, client stock-app): endpoint permissions only count");
    }

    [Theory]
    [InlineData("client_id", "stock-app", "stock-app")]
    [InlineData("azp", "stock-app", "stock-app")]
    [InlineData("sub", "somebody", "unknown")]
    [InlineData("client_id", " ", "unknown")]
    public void TheClient_ShouldBeReadFromTheStandardsClaims(
        string type,
        string value,
        string client)
    {
        Report().Refused("GET /report/client", "permission_missing", Caller(type, value));

        _logger.LatestRecord.Message.ShouldBe($"GET /report/client refused a caller (permission_missing, client {client})");
    }

    [Fact]
    public void TheClient_ShouldBeReadFromTheClaimTheOptionsName()
    {
        var options = new EndpointPermissionOptions();
        options.ClientClaimTypes.Add("application");

        Report(options).Refused("GET /report/client", "permission_missing", Caller("application", "stock-app"));

        _logger.LatestRecord.Message.ShouldContain("client stock-app");
    }

    [Fact]
    public void AClientNamedByALoginThatDidNotPass_ShouldBeUnknown()
    {
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("client_id", "stock-app")]));

        Report().Refused("GET /report/client", "invalid_token", caller);

        _logger.LatestRecord.Message.ShouldContain("client unknown");
    }

    private EndpointAuthorizationReport Report(EndpointPermissionOptions? options = null)
        => new(Options.Create(options ?? new EndpointPermissionOptions()), _logger);

    private static ClaimsPrincipal Caller(
        string type,
        string value)
        => new(new ClaimsIdentity([new Claim(type, value)], "test"));
}
