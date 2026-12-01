using System;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.MessageBus.ErrorQueues;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.ErrorQueues;

/// <summary>Which wait applies before a message's next redelivery, and when it is given up.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class RedeliveryScheduleTests
{
    private static readonly DateTimeOffset DeadLetteredOn = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly RedeliverySchedule Defaults = new(new ErrorQueueRedeliveryOptions().Waits);

    [Fact]
    public void Defaults_ShouldBeFourRedeliveries_After1Min5Min15MinAnd1Hour()
    {
        Defaults.Redeliveries.ShouldBe(4);
        Defaults.ToString().ShouldBe("00:01:00, 00:05:00, 00:15:00, 01:00:00");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 5)]
    [InlineData(2, 15)]
    [InlineData(3, 60)]
    public void WaitAfter_ShouldBeTheWaitForTheNextRedelivery(int redeliveries, int minutes)
        => Defaults.WaitAfter(redeliveries).ShouldBe(TimeSpan.FromMinutes(minutes));

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(int.MaxValue)]
    public void WaitAfter_ShouldBeNone_AndTheMessageGivenUp_AfterTheLastRedelivery(int redeliveries)
    {
        Defaults.WaitAfter(redeliveries).ShouldBeNull();
        Defaults.IsGivenUp(redeliveries).ShouldBeTrue();
    }

    [Fact]
    public void WaitAfter_ShouldTreatANegativeCountAsNone()
        => Defaults.WaitAfter(-1).ShouldBe(TimeSpan.FromMinutes(1));

    [Theory]
    [InlineData(0, 59, false)]
    [InlineData(0, 60, true)]
    [InlineData(1, 299, false)]
    [InlineData(1, 300, true)]
    [InlineData(3, 3599, false)]
    [InlineData(3, 3600, true)]
    public void IsDue_ShouldBeTrue_OnceTheWaitIsOver(int redeliveries, int secondsLater, bool due)
        => Defaults.IsDue(redeliveries, DeadLetteredOn, DeadLetteredOn.AddSeconds(secondsLater)).ShouldBe(due);

    [Fact]
    public void IsDue_ShouldBeFalse_ForAMessageGivenUp_HoweverLongItWaited()
        => Defaults.IsDue(4, DeadLetteredOn, DateTimeOffset.MaxValue).ShouldBeFalse();

    [Fact]
    public void IsDue_ShouldBeFalse_WhenTheStampIsLaterThanNow()
        => Defaults.IsDue(0, DeadLetteredOn, DeadLetteredOn.AddMinutes(-1)).ShouldBeFalse();

    [Fact]
    public void ASchedule_ShouldKeepItsWaits_WhenTheListItCameFromChanges()
    {
        TimeSpan[] waits = [TimeSpan.FromSeconds(30)];
        var schedule = new RedeliverySchedule(waits);

        waits[0] = TimeSpan.FromHours(1);

        schedule.WaitAfter(0).ShouldBe(TimeSpan.FromSeconds(30));
        schedule.IsGivenUp(1).ShouldBeTrue();
    }
}
