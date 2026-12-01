using System;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.MessageBus.ErrorQueues;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.ErrorQueues;

/// <summary>What the error queue redelivery assumes of its options, checked when the host starts.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ErrorQueueRedeliveryOptionsValidatorTests
{
    private static readonly ErrorQueueRedeliveryOptionsValidator Validator = new();

    [Fact]
    public void Validate_ShouldPass_WhenTheOptionsAreTheDefaults()
        => Validator.Validate(name: null, new ErrorQueueRedeliveryOptions()).Succeeded.ShouldBeTrue();

    [Fact]
    public void Defaults_ShouldBe1Min5Min15MinAnd1Hour_LookingEveryMinuteAt100()
    {
        var options = new ErrorQueueRedeliveryOptions();

        options.Waits.ShouldBe([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)]);
        options.LookInterval.ShouldBe(TimeSpan.FromMinutes(1));
        options.MessagesPerLook.ShouldBe(100);
    }

    [Fact]
    public void Validate_ShouldPass_WithOneZeroWaitAndOneMessagePerLook()
        => Validator.Validate(name: null, new ErrorQueueRedeliveryOptions
        {
            Waits = [TimeSpan.Zero],
            LookInterval = TimeSpan.FromMilliseconds(1),
            MessagesPerLook = 1,
        }).Succeeded.ShouldBeTrue();

    [Fact]
    public void Validate_ShouldNameEveryWrongKey_WhenSeveralAreWrong()
    {
        var result = Validator.Validate(name: null, new ErrorQueueRedeliveryOptions
        {
            Waits = [TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(-1), TimeSpan.FromDays(50)],
            LookInterval = TimeSpan.Zero,
            MessagesPerLook = 0,
        });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldBe(
        [
            "The error queue redelivery's Waits:1 must be between 0 and 49.7 days; it is -00:00:01.",
            "The error queue redelivery's Waits:2 must be between 0 and 49.7 days; it is 50.00:00:00.",
            "The error queue redelivery's LookInterval must be positive and at most 49.7 days; it is 00:00:00.",
            "The error queue redelivery's MessagesPerLook must be at least 1; it is 0.",
        ]);
    }

    [Fact]
    public void Validate_ShouldFail_WhenThereAreNoWaits()
        => Validator.Validate(name: null, new ErrorQueueRedeliveryOptions { Waits = [] })
            .Failures.ShouldHaveSingleItem()
            .ShouldBe("The error queue redelivery's Waits must have at least one wait (one per redelivery); it has none.");

    [Fact]
    public void Validate_ShouldFail_WhenTheWaitsAreNull()
        => Validator.Validate(name: null, new ErrorQueueRedeliveryOptions { Waits = null! })
            .Failed.ShouldBeTrue();

    [Fact]
    public void Validate_ShouldFail_WhenTheLookIntervalIsNegativeOrTooLong()
    {
        Validator.Validate(name: null, new ErrorQueueRedeliveryOptions { LookInterval = TimeSpan.FromSeconds(-1) }).Failed.ShouldBeTrue();
        Validator.Validate(name: null, new ErrorQueueRedeliveryOptions { LookInterval = TimeSpan.FromDays(50) }).Failed.ShouldBeTrue();
    }
}
