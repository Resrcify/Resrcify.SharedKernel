using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Resrcify.SharedKernel.Web.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class BoundedNamesTests
{
    [Fact]
    public void NamesPastTheLimit_ShouldBecomeOther_AndTheFirstOnesStay()
    {
        var names = new BoundedNames(limit: 2, maxLength: 10);

        var kept = Enumerable.Range(1, 1000)
            .Select(number => names.Keep(number.ToString(CultureInfo.InvariantCulture)))
            .Distinct();

        kept.ShouldBe(["1", "2", BoundedNames.Other]);
        names.Keep("2").ShouldBe("2");
        names.Keep("3").ShouldBe(BoundedNames.Other);
    }

    [Fact]
    public void ALongName_ShouldBecomeOther_AndTakeNoPlace()
    {
        var names = new BoundedNames(limit: 1, maxLength: 3);

        names.Keep("abcd").ShouldBe(BoundedNames.Other);
        names.Keep("abc").ShouldBe("abc");
    }
}
