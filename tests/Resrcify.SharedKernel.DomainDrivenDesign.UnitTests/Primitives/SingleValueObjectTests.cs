using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.DomainDrivenDesign.UnitTests.Primitives;

// Each SingleValueObject is checked against the same value object written on ValueObject, the way every single-value
// value object was written before it: same pairs equal and unequal through every way of asking, equal hashes for equal
// values, the same ToString.
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public class SingleValueObjectTests
{
    public static TheoryData<string?, string?> StringPairs => new()
    {
        { "UNIT_A", "UNIT_A" },
        { "UNIT_A", "UNIT_B" },
        { "UNIT_A", "unit_a" },
        { "", "" },
        { "", null },
        { null, null },
        { "UNIT_A", string.Concat("UNIT", "_A") },
    };

    public static TheoryData<int, int> IntPairs => new()
    {
        { 0, 0 },
        { 1, 1 },
        { 1, 2 },
        { -1, 1 },
        { int.MaxValue, int.MinValue },
    };

    public static TheoryData<Guid, Guid> GuidPairs => new()
    {
        { Guid.Empty, Guid.Empty },
        { new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11) },
        { new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), new Guid(2, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11) },
        { Guid.Empty, new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11) },
    };

    public static TheoryData<double, double> DoublePairs => new()
    {
        { 1.5, 1.5 },
        { 1.5, 2.5 },
        { double.NaN, double.NaN },
        { 0.0, -0.0 },
        { double.PositiveInfinity, double.PositiveInfinity },
    };

    [Theory]
    [MemberData(nameof(StringPairs))]
    public void Equality_ShouldAnswerAsValueObject_ForStrings(string? left, string? right)
        => ShouldAnswerAsValueObject(left, right);

    [Theory]
    [MemberData(nameof(IntPairs))]
    public void Equality_ShouldAnswerAsValueObject_ForInts(int left, int right)
        => ShouldAnswerAsValueObject(left, right);

    [Theory]
    [MemberData(nameof(GuidPairs))]
    public void Equality_ShouldAnswerAsValueObject_ForGuids(Guid left, Guid right)
        => ShouldAnswerAsValueObject(left, right);

    [Theory]
    [MemberData(nameof(DoublePairs))]
    public void Equality_ShouldAnswerAsValueObject_ForDoubles(double left, double right)
        => ShouldAnswerAsValueObject(left, right);

    [Theory]
    [InlineData("A", "A")]
    [InlineData("A", "B")]
    public void Equality_ShouldAnswerAsValueObject_ForAValueObjectValue(string left, string right)
        => ShouldAnswerAsValueObject(new LegacyId<string>(left), new LegacyId<string>(right));

    [Fact]
    public void Equals_ShouldBeFalse_ForTwoTypesWithTheSameValue()
    {
        var fast = FastId<string>.From("A");
        var other = OtherFastId.From("A");
        var legacy = new LegacyId<string>("A");

        fast.Equals(other).ShouldBeFalse();
        fast.Equals((object)other).ShouldBeFalse();
        (fast == other).ShouldBeFalse();
        (fast != other).ShouldBeTrue();
        fast.Equals(legacy).ShouldBeFalse();
        legacy.Equals(fast).ShouldBeFalse();
        (fast == legacy).ShouldBeFalse();
        new HashSet<ValueObject> { fast, other, legacy }.Count.ShouldBe(3);
    }

    [Fact]
    public void Equals_ShouldBeFalse_ForNullAndForAnotherKindOfObject()
    {
        var fast = FastId<int>.From(5);
        var none = Opaque<FastId<int>>(null);

        fast.Equals(none).ShouldBeFalse();
        fast.Equals((object?)none).ShouldBeFalse();
        ValueObject? noneAsBase = none;
        fast.Equals(noneAsBase).ShouldBeFalse();
        fast.Equals(5).ShouldBeFalse();
        (fast == none).ShouldBeFalse();
        (none == Opaque<FastId<int>>(null)).ShouldBeTrue();
        (fast != none).ShouldBeTrue();
    }

    [Fact]
    public void Equals_ShouldBeTrue_ForTheSameInstance()
    {
        var fast = FastId<string>.From("A");
        var same = Opaque(fast);

        fast.Equals(same).ShouldBeTrue();
        (fast == same).ShouldBeTrue();
    }

    [Fact]
    public void ToString_ShouldPrintTheValue_FromTheBaseAtomicValues_WhenTheTypeHasNoneOfItsOwn()
    {
        BareId.From("UNIT_A").ToString().ShouldBe(new LegacyId<string>("UNIT_A").ToString());
        BareId.From("UNIT_A").GetAtomicValues().ShouldBe(["UNIT_A"]);
        BareId.From("A").ShouldBe(BareId.From("A"));
    }

    [Fact]
    public void ToString_ShouldUseTheTypesOwnAtomicValues_WhenItKeepsThem()
    {
        var prefixed = PrefixedId.From("A");

        prefixed.ToString().ShouldBe("id:A");
        prefixed.ShouldBe(PrefixedId.From("A"));
    }

    [Fact]
    public void DictionaryAndSet_ShouldFindEqualValues_AsWithValueObject()
    {
        var map = Enumerable.Range(0, 64).ToDictionary(index => FastId<string>.From($"UNIT_{index}"), index => index);
        var legacyMap = Enumerable.Range(0, 64).ToDictionary(index => new LegacyId<string>($"UNIT_{index}"), index => index);

        for (var index = 0; index < 64; index++)
        {
            map[FastId<string>.From($"UNIT_{index}")].ShouldBe(index);
            legacyMap[new LegacyId<string>($"UNIT_{index}")].ShouldBe(index);
        }
        map.ContainsKey(FastId<string>.From("UNIT_64")).ShouldBeFalse();
        new HashSet<FastId<int>> { FastId<int>.From(1), FastId<int>.From(1), FastId<int>.From(2) }.Count.ShouldBe(2);
    }

    [Fact]
    public void Entity_ShouldCompareIds_ThatAreSingleValueObjects()
    {
        var first = new Thing(FastId<Guid>.From(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)));
        var same = new Thing(FastId<Guid>.From(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)));
        var other = new Thing(FastId<Guid>.From(Guid.Empty));

        (first == same).ShouldBeTrue();
        (first == other).ShouldBeFalse();
        first.GetHashCode().ShouldBe(same.GetHashCode());
    }

    [Fact]
    public void Constructor_ShouldThrow_WhenTheFirstTypeArgumentIsNotTheClassItself()
    {
        var failure = Should.Throw<InvalidOperationException>(() => new NotItself());

        failure.Message.ShouldContain(nameof(NotItself));
    }

    [Fact]
    public void Comparisons_ShouldAllocateNothing()
    {
        var left = FastId<Guid>.From(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11));
        var right = FastId<Guid>.From(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11));
        var text = FastId<string>.From("UNIT_A");
        var sameText = FastId<string>.From(string.Concat("UNIT", "_A"));
        var map = new Dictionary<FastId<string>, int> { [text] = 1 };
        ValueObject boxedLeft = left;
        ValueObject boxedRight = right;

        var found = Compare(left, right, boxedLeft, boxedRight, text, sameText, map);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1_000; round++)
            found += Compare(left, right, boxedLeft, boxedRight, text, sameText, map);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        found.ShouldBe(1_001 * 7);
        allocated.ShouldBe(0L);
    }

    private static int Compare(
        FastId<Guid> left,
        FastId<Guid> right,
        ValueObject boxedLeft,
        ValueObject boxedRight,
        FastId<string> text,
        FastId<string> sameText,
        Dictionary<FastId<string>, int> map)
    {
        var found = 0;
        found += left.Equals(right) ? 1 : 0;
        found += left.Equals((object)right) ? 1 : 0;
        found += boxedLeft.Equals(boxedRight) ? 1 : 0;
        found += left == right ? 1 : 0;
        found += left.GetHashCode() == right.GetHashCode() ? 1 : 0;
        found += text.GetHashCode() == sameText.GetHashCode() ? 1 : 0;
        found += map.TryGetValue(sameText, out var value) ? value : 0;
        return found;
    }

    private static void ShouldAnswerAsValueObject<TValue>(TValue left, TValue right)
    {
        var fastLeft = FastId<TValue>.From(left);
        var fastRight = FastId<TValue>.From(right);
        var legacyLeft = new LegacyId<TValue>(left);
        var legacyRight = new LegacyId<TValue>(right);
        var expected = legacyLeft.Equals(legacyRight);

        fastLeft.Equals(fastRight).ShouldBe(expected);
        fastLeft.Equals((object)fastRight).ShouldBe(expected);
        fastLeft.Equals((ValueObject)fastRight).ShouldBe(expected);
        ValueObject leftAsBase = fastLeft;
        leftAsBase.Equals(fastRight).ShouldBe(expected);
        (fastLeft == fastRight).ShouldBe(legacyLeft == legacyRight);
        (fastLeft != fastRight).ShouldBe(legacyLeft != legacyRight);
        fastRight.Equals(fastLeft).ShouldBe(legacyRight.Equals(legacyLeft));
        EqualityComparer<FastId<TValue>>.Default.Equals(fastLeft, fastRight).ShouldBe(expected);
        if (expected)
            fastLeft.GetHashCode().ShouldBe(fastRight.GetHashCode());
        fastLeft.ToString().ShouldBe(legacyLeft.ToString());
        fastLeft.GetAtomicValues().ShouldBe(legacyLeft.GetAtomicValues());
    }

    private static T? Opaque<T>(T? value)
        where T : class
        => value;

    // The value object as it was written on ValueObject.
    private sealed class LegacyId<TValue>(TValue value)
        : ValueObject
    {
        public TValue Value { get; } = value;

        public override IEnumerable<object> GetAtomicValues()
        {
            yield return Value!;
        }
    }

    // The same value object switched to SingleValueObject by its base class alone: its GetAtomicValues stays.
    private sealed class FastId<TValue>
        : SingleValueObject<FastId<TValue>, TValue>,
        ISingleValueObject<FastId<TValue>, TValue>
    {
        public TValue Value { get; }

        private FastId(TValue value)
            => Value = value;

        public static Result<FastId<TValue>> Create(TValue value)
            => new FastId<TValue>(value);

        public static FastId<TValue> From(TValue value)
            => Create(value).Value;

        public override IEnumerable<object> GetAtomicValues()
        {
            yield return Value!;
        }
    }

    private sealed class OtherFastId
        : SingleValueObject<OtherFastId, string>,
        ISingleValueObject<OtherFastId, string>
    {
        public string Value { get; }

        private OtherFastId(string value)
            => Value = value;

        public static Result<OtherFastId> Create(string value)
            => new OtherFastId(value);

        public static OtherFastId From(string value)
            => Create(value).Value;
    }

    // A single-value object with no GetAtomicValues of its own.
    private sealed class BareId
        : SingleValueObject<BareId, string>,
        ISingleValueObject<BareId, string>
    {
        public string Value { get; }

        private BareId(string value)
            => Value = value;

        public static Result<BareId> Create(string value)
            => new BareId(value);

        public static BareId From(string value)
            => Create(value).Value;
    }

    // Its own atomic values print differently; equality stays its Value's.
    private sealed class PrefixedId
        : SingleValueObject<PrefixedId, string>,
        ISingleValueObject<PrefixedId, string>
    {
        public string Value { get; }

        private PrefixedId(string value)
            => Value = value;

        public static Result<PrefixedId> Create(string value)
            => new PrefixedId(value);

        public static PrefixedId From(string value)
            => Create(value).Value;

        public override IEnumerable<object> GetAtomicValues()
        {
            yield return $"id:{Value}";
        }
    }

    // Names another value object as its TSelf: refused when made, as every comparison reads it as its TSelf.
    private sealed class NotItself
        : SingleValueObject<BareId, string>;

    private sealed class Thing(FastId<Guid> id)
        : Entity<FastId<Guid>>(id);
}
