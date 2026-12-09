// A benchmark of value object shapes: the shapes declared here keep only what the measured work needs.
#pragma warning disable S2178, S2743, CA1815, CA1000, S4035, CA1067, S1210, S3358
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using BenchmarkDotNet.Attributes;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.PerformanceTests.Results;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.PerformanceTests.DomainDrivenDesign;

/// <summary>
/// Four shapes of a single-value value object over the same work: <c>Class</c> (derives <see cref="ValueObject"/>
/// and compares through <see cref="ValueObject.GetAtomicValues"/>), <c>Single</c> (the same class deriving
/// <see cref="SingleValueObject{TSelf, TValue}"/> instead: compares its <c>Value</c>), <c>Equatable</c> (derives
/// <see cref="ValueObject"/> and writes its own <see cref="IEquatable{T}"/>, hash and operators) and <c>Struct</c> (a
/// <c>readonly record struct</c>). Each wraps a reference type (<see cref="string"/>), a 16-byte value
/// (<see cref="Guid"/>) and a 4-byte value (<see cref="int"/>).
/// </summary>
[MemoryDiagnoser]
[Config(typeof(ShortConfig))]
[GenericTypeArguments(typeof(string))]
[GenericTypeArguments(typeof(Guid))]
[GenericTypeArguments(typeof(int))]
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "BenchmarkDotNet runs instance methods")]
public class ValueObjectShapeBenchmarks<TValue>
    where TValue : notnull
{
    private const int Keys = 64;
    private static readonly Error Empty = Error.Validation("Bench.Empty", "The value is empty.");

    private TValue _sample = default!;
    private ClassId<TValue> _classA = null!;
    private ClassId<TValue> _classB = null!;
    private SingleId<TValue> _singleA = null!;
    private SingleId<TValue> _singleB = null!;
    private EquatableId<TValue> _equatableA = null!;
    private EquatableId<TValue> _equatableB = null!;
    private StructId<TValue> _structA;
    private StructId<TValue> _structB;
    private ClassId<TValue>[] _classKeys = [];
    private SingleId<TValue>[] _singleKeys = [];
    private EquatableId<TValue>[] _equatableKeys = [];
    private StructId<TValue>[] _structKeys = [];
    private Dictionary<ClassId<TValue>, int> _classMap = [];
    private Dictionary<SingleId<TValue>, int> _singleMap = [];
    private Dictionary<EquatableId<TValue>, int> _equatableMap = [];
    private Dictionary<StructId<TValue>, int> _structMap = [];

    [GlobalSetup]
    public void Setup()
    {
        var samples = Enumerable.Range(0, Keys).Select(Sample).ToArray();
        _sample = samples[0];
        var sameSample = Sample(0);
        _classA = new ClassId<TValue>(_sample);
        _classB = new ClassId<TValue>(sameSample);
        _singleA = SingleId<TValue>.From(_sample);
        _singleB = SingleId<TValue>.From(sameSample);
        _equatableA = new EquatableId<TValue>(_sample);
        _equatableB = new EquatableId<TValue>(sameSample);
        _structA = new StructId<TValue>(_sample);
        _structB = new StructId<TValue>(sameSample);

        _classMap = samples.ToDictionary(value => new ClassId<TValue>(value), _ => 1);
        _singleMap = samples.ToDictionary(value => SingleId<TValue>.From(value), _ => 1);
        _equatableMap = samples.ToDictionary(value => new EquatableId<TValue>(value), _ => 1);
        _structMap = samples.ToDictionary(value => new StructId<TValue>(value), _ => 1);
        _classKeys = [.. samples.Select(value => new ClassId<TValue>(value))];
        _singleKeys = [.. samples.Select(value => SingleId<TValue>.From(value))];
        _equatableKeys = [.. samples.Select(value => new EquatableId<TValue>(value))];
        _structKeys = [.. samples.Select(value => new StructId<TValue>(value))];
    }

    // A fresh instance per call, so equal values are never the same reference.
    private static TValue Sample(int index)
        => (TValue)(object)(typeof(TValue) == typeof(string)
            ? string.Concat("UNIT_", index.ToString(System.Globalization.CultureInfo.InvariantCulture), "_ID")
            : typeof(TValue) == typeof(Guid)
                ? new Guid(index, 7, 11, 1, 2, 3, 4, 5, 6, 7, 8)
                : 1_000 + index);

    [BenchmarkCategory("Make"), Benchmark(Baseline = true)]
    public ClassId<TValue> Make_Class()
        => new(_sample);

    [BenchmarkCategory("Make"), Benchmark]
    public SingleId<TValue> Make_Single()
        => SingleId<TValue>.From(_sample);

    [BenchmarkCategory("Make"), Benchmark]
    public EquatableId<TValue> Make_Equatable()
        => new(_sample);

    [BenchmarkCategory("Make"), Benchmark]
    public StructId<TValue> Make_Struct()
        => new(_sample);

    [BenchmarkCategory("Create"), Benchmark(Baseline = true)]
    public Result<ClassId<TValue>> Create_Class()
        => Result
            .Ensure(_sample, (value => value is not null, Empty))
            .Map(value => new ClassId<TValue>(value));

    [BenchmarkCategory("Create"), Benchmark]
    public Result<StructId<TValue>> Create_Struct()
        => Result
            .Ensure(_sample, (value => value is not null, Empty))
            .Map(value => new StructId<TValue>(value));

    [BenchmarkCategory("Equals"), Benchmark(Baseline = true)]
    public bool Equals_Class()
        => _classA.Equals(_classB);

    [BenchmarkCategory("Equals"), Benchmark]
    public bool Equals_Single()
        => _singleA.Equals(_singleB);

    [BenchmarkCategory("Equals"), Benchmark]
    public bool Equals_Single_Operator()
        => _singleA == _singleB;

    [BenchmarkCategory("Equals"), Benchmark]
    public bool Equals_Equatable()
        => _equatableA.Equals(_equatableB);

    [BenchmarkCategory("Equals"), Benchmark]
    public bool Equals_Struct()
        => _structA.Equals(_structB);

    [BenchmarkCategory("Hash"), Benchmark(Baseline = true)]
    public int Hash_Class()
        => _classA.GetHashCode();

    [BenchmarkCategory("Hash"), Benchmark]
    public int Hash_Single()
        => _singleA.GetHashCode();

    [BenchmarkCategory("Hash"), Benchmark]
    public int Hash_Equatable()
        => _equatableA.GetHashCode();

    [BenchmarkCategory("Hash"), Benchmark]
    public int Hash_Struct()
        => _structA.GetHashCode();

    [BenchmarkCategory("Lookup"), Benchmark(Baseline = true, OperationsPerInvoke = Keys)]
    public int Lookup_Class()
    {
        var found = 0;
        foreach (var key in _classKeys)
            found += _classMap.TryGetValue(key, out var value) ? value : 0;
        return found;
    }

    [BenchmarkCategory("Lookup"), Benchmark(OperationsPerInvoke = Keys)]
    public int Lookup_Single()
    {
        var found = 0;
        foreach (var key in _singleKeys)
            found += _singleMap.TryGetValue(key, out var value) ? value : 0;
        return found;
    }

    [BenchmarkCategory("Lookup"), Benchmark(OperationsPerInvoke = Keys)]
    public int Lookup_Equatable()
    {
        var found = 0;
        foreach (var key in _equatableKeys)
            found += _equatableMap.TryGetValue(key, out var value) ? value : 0;
        return found;
    }

    [BenchmarkCategory("Lookup"), Benchmark(OperationsPerInvoke = Keys)]
    public int Lookup_Struct()
    {
        var found = 0;
        foreach (var key in _structKeys)
            found += _structMap.TryGetValue(key, out var value) ? value : 0;
        return found;
    }

    public static void SelfTest()
    {
        var instance = new ValueObjectShapeBenchmarks<TValue>();
        instance.Setup();
        if (!instance.Equals_Class() || !instance.Equals_Single() || !instance.Equals_Single_Operator() ||
            !instance.Equals_Equatable() || !instance.Equals_Struct())
            throw new InvalidOperationException("Equal values compared unequal.");
        if (instance.Lookup_Class() != Keys || instance.Lookup_Single() != Keys ||
            instance.Lookup_Equatable() != Keys || instance.Lookup_Struct() != Keys)
            throw new InvalidOperationException("A lookup missed a key.");
        _ = instance.Create_Class();
        _ = instance.Create_Struct();
    }
}

/// <summary>
/// A three-field value object (an enum and two strings), compared the <see cref="ValueObject"/> way and as a
/// <c>readonly record struct</c>: what a class value object that stays a class pays per comparison.
/// </summary>
[MemoryDiagnoser]
[Config(typeof(ShortConfig))]
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "BenchmarkDotNet runs instance methods")]
public class ValueObjectEqualityBenchmarks
{
    private readonly ClassReference _classA = new(ReferenceTable.Units, string.Concat("UNIT", "_A"), "token");
    private readonly ClassReference _classB = new(ReferenceTable.Units, string.Concat("UNIT", "_A"), "token");
    private readonly StructReference _structA = new(ReferenceTable.Units, string.Concat("UNIT", "_A"), "token");
    private readonly StructReference _structB = new(ReferenceTable.Units, string.Concat("UNIT", "_A"), "token");

    [BenchmarkCategory("Equals"), Benchmark(Baseline = true)]
    public bool Equals_Class()
        => _classA.Equals(_classB);

    [BenchmarkCategory("Equals"), Benchmark]
    public bool Equals_Struct()
        => _structA.Equals(_structB);

    [BenchmarkCategory("Hash"), Benchmark(Baseline = true)]
    public int Hash_Class()
        => _classA.GetHashCode();

    [BenchmarkCategory("Hash"), Benchmark]
    public int Hash_Struct()
        => _structA.GetHashCode();

    public static void SelfTest()
    {
        var instance = new ValueObjectEqualityBenchmarks();
        if (!instance.Equals_Class() || !instance.Equals_Struct())
            throw new InvalidOperationException("Equal values compared unequal.");
    }
}

public enum ReferenceTable
{
    None = 0,
    Units = 1,
    Abilities = 2,
}

/// <summary>The <see cref="ValueObject"/> shape: equality through the atomic values.</summary>
public sealed class ClassId<TValue>(TValue value)
    : ValueObject
    where TValue : notnull
{
    public TValue Value { get; } = value;

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return Value;
    }
}

/// <summary>
/// The <see cref="SingleValueObject{TSelf, TValue}"/> shape: the <see cref="ClassId{TValue}"/> class with its base
/// switched, equality from its <c>Value</c>.
/// </summary>
public sealed class SingleId<TValue>
    : SingleValueObject<SingleId<TValue>, TValue>,
    ISingleValueObject<SingleId<TValue>, TValue>
    where TValue : notnull
{
    private SingleId(TValue value)
        => Value = value;

    public TValue Value { get; }

    public static Result<SingleId<TValue>> Create(TValue value)
        => new SingleId<TValue>(value);

    public static SingleId<TValue> From(TValue value)
        => new(value);

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return Value;
    }
}

/// <summary>A <see cref="ValueObject"/> that writes its own equality, hash and operators over its one value.</summary>
public sealed class EquatableId<TValue>(TValue value)
    : ValueObject, IEquatable<EquatableId<TValue>>
    where TValue : notnull
{
    public TValue Value { get; } = value;

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return Value;
    }

    public bool Equals(EquatableId<TValue>? other)
        => other is not null && EqualityComparer<TValue>.Default.Equals(Value, other.Value);

    public override bool Equals(object? obj)
        => obj is EquatableId<TValue> other && Equals(other);

    public override int GetHashCode()
        => EqualityComparer<TValue>.Default.GetHashCode(Value);

    public static bool operator ==(EquatableId<TValue>? left, EquatableId<TValue>? right)
        => left is null ? right is null : left.Equals(right);

    public static bool operator !=(EquatableId<TValue>? left, EquatableId<TValue>? right)
        => !(left == right);
}

/// <summary>The struct shape: a <c>readonly record struct</c>, value equality generated by the compiler.</summary>
public readonly record struct StructId<TValue>(TValue Value)
    where TValue : notnull;

/// <summary>A three-field <see cref="ValueObject"/>.</summary>
public sealed class ClassReference(ReferenceTable table, string id, string token)
    : ValueObject
{
    public ReferenceTable Table { get; } = table;
    public string Id { get; } = id;
    public string Token { get; } = token;

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return Table;
        yield return Id;
        yield return Token;
    }
}

/// <summary>The same three fields as a <c>readonly record struct</c>.</summary>
public readonly record struct StructReference(ReferenceTable Table, string Id, string Token);
