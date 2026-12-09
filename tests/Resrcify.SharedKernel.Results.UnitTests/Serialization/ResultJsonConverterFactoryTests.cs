using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Results.UnitTests.Serialization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ResultJsonConverterFactoryTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // The exact JSON Resrcify.SharedKernel.Results 5.2.0 (results as classes) writes for the same results, with the web
    // defaults and with no options: a 5.x service and this one read each other's results, cache entries and messages.
    [Theory]
    [InlineData(true, "success-record", """{"value":{"name":"Han","level":3},"isSuccess":true,"isFailure":false,"errors":[]}""")]
    [InlineData(true, "success-int", """{"value":7,"isSuccess":true,"isFailure":false,"errors":[]}""")]
    [InlineData(true, "failure-two", """{"isSuccess":false,"isFailure":true,"errors":[{"code":"Player.NotFound","message":"No player.","type":2},{"code":"Player.Taken","message":"Taken.","type":3}]}""")]
    [InlineData(true, "plain-success", """{"isSuccess":true,"isFailure":false,"errors":[]}""")]
    [InlineData(true, "plain-failure", """{"isSuccess":false,"isFailure":true,"errors":[{"code":"Player.Taken","message":"Taken.","type":3}]}""")]
    [InlineData(false, "success-record", """{"Value":{"Name":"Han","Level":3},"IsSuccess":true,"IsFailure":false,"Errors":[]}""")]
    [InlineData(false, "success-int", """{"Value":7,"IsSuccess":true,"IsFailure":false,"Errors":[]}""")]
    [InlineData(false, "failure-two", """{"IsSuccess":false,"IsFailure":true,"Errors":[{"Code":"Player.NotFound","Message":"No player.","Type":2},{"Code":"Player.Taken","Message":"Taken.","Type":3}]}""")]
    [InlineData(false, "plain-success", """{"IsSuccess":true,"IsFailure":false,"Errors":[]}""")]
    [InlineData(false, "plain-failure", """{"IsSuccess":false,"IsFailure":true,"Errors":[{"Code":"Player.Taken","Message":"Taken.","Type":3}]}""")]
    public void Serialize_ShouldWriteTheBytes52Wrote(bool web, string shape, string written)
    {
        var options = web ? Web : new JsonSerializerOptions();
        var notFound = Error.NotFound("Player.NotFound", "No player.");
        var taken = Error.Conflict("Player.Taken", "Taken.");

        var json = shape switch
        {
            "success-record" => JsonSerializer.Serialize(Result.Success(new Ranked("Han", 3)), options),
            "success-int" => JsonSerializer.Serialize(Result.Success(7), options),
            "failure-two" => JsonSerializer.Serialize(Result.Failure<Ranked>([notFound, taken]), options),
            "plain-success" => JsonSerializer.Serialize(Result.Success(), options),
            _ => JsonSerializer.Serialize(Result.Failure(taken), options),
        };

        json.ShouldBe(written);
    }

    [Fact]
    public void Serialize_ShouldWriteAnOutcomeAsTheResultItConvertsTo()
    {
        Outcome<Ranked, Taken> found = new Ranked("Han", 3);
        Outcome<Ranked, Taken> taken = new Taken();
        Outcome<Ranked, Taken> missing = Error.NotFound("Player.NotFound", "No player.");

        foreach (var outcome in new[] { found, taken, missing })
            JsonSerializer.Serialize(outcome, Web).ShouldBe(JsonSerializer.Serialize((Result<Ranked>)outcome, Web));
    }

    [Fact]
    public void Deserialize_ShouldReadAnOutcome_TheTypedErrorAsAFailureHoldingIt()
    {
        Outcome<Ranked, Taken> found = new Ranked("Han", 3);
        Outcome<Ranked, Taken> taken = new Taken();

        var readFound = JsonSerializer.Deserialize<Outcome<Ranked, Taken>>(JsonSerializer.Serialize(found, Web), Web);
        var readTaken = JsonSerializer.Deserialize<Outcome<Ranked, Taken>>(JsonSerializer.Serialize(taken, Web), Web);

        readFound.Value.ShouldBe(new Ranked("Han", 3));
        var failure = readTaken switch
        {
            Ranked => "value",
            Taken => "typed",
            Failure f => f.Errors.ShouldHaveSingleItem().Code,
        };
        failure.ShouldBe("Player.Taken");
        readTaken.Errors.ShouldHaveSingleItem().Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public void Serialize_ShouldWriteTheErrorsWithoutAValue_WhenTheResultIsAFailure()
    {
        var json = JsonSerializer.Serialize(Result.Failure<int>(Error.NotFound("Player.NotFound", "No player.")), Web);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("isSuccess").GetBoolean().ShouldBeFalse();
        document.RootElement.GetProperty("isFailure").GetBoolean().ShouldBeTrue();
        document.RootElement.GetProperty("errors")[0].GetProperty("code").GetString().ShouldBe("Player.NotFound");
        document.RootElement.TryGetProperty("value", out _).ShouldBeFalse();
    }

    [Fact]
    public void Deserialize_ShouldRoundTripASuccess_WhenTheResultHasAValue()
    {
        var json = JsonSerializer.Serialize(Result.Success(new Player("Han")), Web);

        var result = JsonSerializer.Deserialize<Result<Player>>(json, Web);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(new Player("Han"));
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Deserialize_ShouldRoundTripAFailure_WhenTheResultHasErrors()
    {
        var error = Error.Conflict("Player.Taken", "Taken.");
        var json = JsonSerializer.Serialize(Result.Failure<Player>(error), Web);

        var result = JsonSerializer.Deserialize<Result<Player>>(json, Web);

        result.IsFailure.ShouldBeTrue();
        result.Errors.ShouldBe([error]);
    }

    [Fact]
    public void Deserialize_ShouldRoundTripANonGenericResult_WhenItFailed()
    {
        var json = JsonSerializer.Serialize(Result.Failure(Error.NullValue));

        var result = JsonSerializer.Deserialize<Result>(json);

        result.Errors.ShouldBe([Error.NullValue]);
    }

    [Fact]
    public void Deserialize_ShouldReadTheShapeWrittenBefore40_WhenTheNamesArePascalCase()
    {
        // What a cache held before 4.0: System.Text.Json's default shape, with PascalCase names.
        const string json = """{"Value":{"Name":"Han"},"IsSuccess":true,"IsFailure":false,"Errors":[]}""";

        var result = JsonSerializer.Deserialize<Result<Player>>(json, Web);

        result.Value.ShouldBe(new Player("Han"));
    }

    [Fact]
    public void Deserialize_ShouldThrowAJsonException_WhenAFailureHasNoErrors()
        => Should.Throw<JsonException>(
            () => JsonSerializer.Deserialize<Result<Player>>("""{"isSuccess":false,"errors":[]}""", Web));

    [Theory]
    [MemberData(nameof(NamingPolicies))]
    public void Deserialize_ShouldRoundTrip_WithTheNamingPolicyItWasWrittenWith(JsonNamingPolicy policy)
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = policy };

        var success = JsonSerializer.Deserialize<Result<Player>>(
            JsonSerializer.Serialize(Result.Success(new Player("Han")), options),
            options);
        var failure = JsonSerializer.Deserialize<Result>(
            JsonSerializer.Serialize(Result.Failure(Error.NotFound("Player.NotFound", "No player.")), options),
            options);

        success.Value.ShouldBe(new Player("Han"));
        failure.Errors.ShouldHaveSingleItem().Code.ShouldBe("Player.NotFound");
    }

    public static TheoryData<JsonNamingPolicy> NamingPolicies()
        => new()
        {
            JsonNamingPolicy.SnakeCaseLower,
            JsonNamingPolicy.SnakeCaseUpper,
            JsonNamingPolicy.KebabCaseLower,
            JsonNamingPolicy.CamelCase,
        };

    [Fact]
    public void Deserialize_ShouldThrowAJsonException_WhenAnErrorIsNull()
        => Should.Throw<JsonException>(
            () => JsonSerializer.Deserialize<Result>("""{"isSuccess":false,"errors":[null]}""", Web));

    [Fact]
    public void Deserialize_ShouldThrowAJsonException_WhenIsSuccessIsMissing()
        => Should.Throw<JsonException>(
            () => JsonSerializer.Deserialize<Result>("""{"errors":[]}""", Web));

    [SuppressMessage(
        "Performance",
        "CA1515:Consider making public types internal",
        Justification = "Serialized by System.Text.Json in the tests.")]
    public sealed record Player(string Name);

    [SuppressMessage(
        "Performance",
        "CA1515:Consider making public types internal",
        Justification = "Serialized by System.Text.Json in the tests.")]
    public sealed record Ranked(string Name, int Level);

    private sealed class Taken()
        : Error("Player.Taken", "Taken.", ErrorType.Conflict);
}
