using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Web.Authentication;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authentication;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class TokenAnswerTests
{
    [Theory]
    [InlineData("""{"access_token":"abc","token_type":"Bearer","expires_in":3600}""", 3600)]
    [InlineData("""{"access_token":"abc","token_type":"bearer","expires_in":"3600"}""", 3600)]
    [InlineData("""{"access_token":"abc","expires_in":3600.0,"scope":"orders.read"}""", 3600)]
    [InlineData("""{"access_token":"abc","token_type":"Bearer"}""", 0)]
    [InlineData("""{"access_token":"abc","token_type":"Bearer","expires_in":-1}""", 0)]
    [InlineData("""{"access_token":"abc","token_type":"Bearer","expires_in":1e300}""", int.MaxValue)]
    public async Task AnAnswerWithAToken_ShouldSayHowLongItLives(
        string json,
        int seconds)
    {
        var answer = await ReadAsync(HttpStatusCode.OK, json);

        answer.AccessToken.ShouldBe("abc");
        answer.Lifetime.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData("""{"expires_in":3600}""", "an answer without a usable access token")]
    [InlineData("""{"access_token":""}""", "an answer without a usable access token")]
    [InlineData("""{"access_token":"abc\r\nX-Admin: yes"}""", "an answer without a usable access token")]
    [InlineData("""{"access_token":"två ord"}""", "an answer without a usable access token")]
    [InlineData("""{"access_token":"abc","token_type":"mac"}""", "a token that isn't a bearer token")]
    [InlineData("""{"access_token":{"value":"abc"}}""", "an answer that can't be read")]
    [InlineData("""{"access_token":"abc","expires_in":"soon"}""", "an answer that can't be read")]
    [InlineData("<html>Sign in</html>", "an answer that can't be read")]
    [InlineData("null", "an answer that can't be read")]
    [InlineData("", "an answer that can't be read")]
    public async Task AnAnswerWithoutAUsableToken_ShouldSayWhatIsWrongWithIt(
        string body,
        string refusal)
    {
        var answer = await ReadAsync(HttpStatusCode.OK, body);

        answer.AccessToken.ShouldBeNull();
        answer.Refusal.ShouldBe(refusal);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"invalid_scope"}""", "400 invalid_scope")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"The secret Hunter2 is wrong"}""", "401")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"averyveryverylongerrorcodethatisnotacodeatall"}""", "401")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "try later", "503")]
    [InlineData(HttpStatusCode.Redirect, "", "302")]
    [InlineData(HttpStatusCode.BadRequest, """{"access_token":"abc","token_type":"Bearer","expires_in":3600}""", "400")]
    public async Task ARefusal_ShouldBeItsStatusAndTheStandardsCode(
        HttpStatusCode status,
        string body,
        string refusal)
    {
        var answer = await ReadAsync(status, body);

        answer.AccessToken.ShouldBeNull();
        answer.Refusal.ShouldBe(refusal);
    }

    private static async Task<TokenAnswer> ReadAsync(
        HttpStatusCode status,
        string body)
    {
        using var response = RecordingHandler.Json(status, body);
        return await TokenAnswer.ReadAsync(response, TestContext.Current.CancellationToken);
    }
}
