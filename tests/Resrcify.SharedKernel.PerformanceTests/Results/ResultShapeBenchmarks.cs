// A benchmark of result shapes: the shapes copied here keep only what the measured work needs.
#pragma warning disable S2178, S2743, CA1815, S3358
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.PerformanceTests.Results;

/// <summary>
/// Four shapes of a result over the same work: <c>Class</c> (the 5.x class, copied here), <c>Struct</c> (a plain
/// readonly struct holding the value and the errors), <c>Union</c> (SharedKernel's struct-backed union, read by a
/// switch), and <c>Native</c> (a C# 15 <c>union</c> declaration, which boxes its case). Each runs for a reference type
/// (<see cref="string"/>), a small value type (<see cref="Guid"/>) and a 64-byte value type.
/// </summary>
[MemoryDiagnoser]
[Config(typeof(ShortConfig))]
[GenericTypeArguments(typeof(string))]
[GenericTypeArguments(typeof(Guid))]
[GenericTypeArguments(typeof(Large))]
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "BenchmarkDotNet runs instance methods")]
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Benchmark")]
public class ResultShapeBenchmarks<T>
{
    private static readonly Error NotFound = Error.NotFound("Bench.NotFound", "Not found.");
    private T _sample = default!;

    [GlobalSetup]
    public void Setup()
        => _sample = (T)(object)(typeof(T) == typeof(string)
            ? "a value"
            : typeof(T) == typeof(Guid)
                ? Guid.NewGuid()
                : new Large(1, 2, 3, 4, 5, 6, 7, 8));

    // ---- success: make, then read the value ----

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Success")]
    public T Class_Success()
    {
        var result = ClassResult<T>.Success(_sample);
        return result.IsSuccess ? result.Value : default!;
    }

    [Benchmark]
    [BenchmarkCategory("Success")]
    public T Struct_Success()
    {
        var result = StructResult<T>.Success(_sample);
        return result.IsSuccess ? result.Value : default!;
    }

    [Benchmark]
    [BenchmarkCategory("Success")]
    public T Union_Success()
        => Result.Success(_sample) switch
        {
            T value => value,
            _ => default!,
        };

    [Benchmark]
    [BenchmarkCategory("Success")]
    public T Native_Success()
        => new NativeResult<T>(_sample) switch
        {
            T value => value,
            _ => default!,
        };

    // ---- failure: make with one error, then read it ----

    [Benchmark]
    [BenchmarkCategory("Failure")]
    public Error Class_Failure()
    {
        var result = ClassResult<T>.Failure(NotFound);
        return result.IsFailure ? result.Errors[0] : Error.None;
    }

    [Benchmark]
    [BenchmarkCategory("Failure")]
    public Error Struct_Failure()
    {
        var result = StructResult<T>.Failure(NotFound);
        return result.IsFailure ? result.Errors[0] : Error.None;
    }

    [Benchmark]
    [BenchmarkCategory("Failure")]
    public Error Union_Failure()
        => Result.Failure<T>(NotFound) switch
        {
            Failure failure => failure.Errors[0],
            _ => Error.None,
        };

    [Benchmark]
    [BenchmarkCategory("Failure")]
    public Error Native_Failure()
        => new NativeResult<T>(new Failure(NotFound)) switch
        {
            Failure failure => failure.Errors[0],
            _ => Error.None,
        };

    // ---- a handler's answer through Task<> (completes synchronously, as most do) ----

    [Benchmark]
    [BenchmarkCategory("Task")]
    public async Task<bool> Class_Task() => (await ClassHandler()).IsSuccess;

    [Benchmark]
    [BenchmarkCategory("Task")]
    public async Task<bool> Struct_Task() => (await StructHandler()).IsSuccess;

    [Benchmark]
    [BenchmarkCategory("Task")]
    public async Task<bool> Union_Task() => (await UnionHandler()).IsSuccess;

    [Benchmark]
    [BenchmarkCategory("Task")]
    public async Task<bool> Native_Task() => (await NativeHandler()).Value is T;

    // ---- the same through ValueTask<> ----

    [Benchmark]
    [BenchmarkCategory("ValueTask")]
    public async ValueTask<bool> Class_ValueTask() => (await ClassValueHandler()).IsSuccess;

    [Benchmark]
    [BenchmarkCategory("ValueTask")]
    public async ValueTask<bool> Struct_ValueTask() => (await StructValueHandler()).IsSuccess;

    [Benchmark]
    [BenchmarkCategory("ValueTask")]
    public async ValueTask<bool> Union_ValueTask() => (await UnionValueHandler()).IsSuccess;

    [Benchmark]
    [BenchmarkCategory("ValueTask")]
    public async ValueTask<bool> Native_ValueTask() => (await NativeValueHandler()).Value is T;

    // ---- a short chain: Map, Bind, Map ----

    [Benchmark]
    [BenchmarkCategory("Chain")]
    public bool Class_Chain()
        => ClassResult<T>.Success(_sample)
            .Map(static value => value)
            .Bind(static value => ClassResult<T>.Success(value))
            .Map(static value => value)
            .IsSuccess;

    [Benchmark]
    [BenchmarkCategory("Chain")]
    public bool Struct_Chain()
        => StructResult<T>.Success(_sample)
            .Map(static value => value)
            .Bind(static value => StructResult<T>.Success(value))
            .Map(static value => value)
            .IsSuccess;

    [Benchmark]
    [BenchmarkCategory("Chain")]
    public bool Union_Chain()
        => Result.Success(_sample)
            .Map(static value => value)
            .Bind(static value => Result.Success(value))
            .Map(static value => value)
            .IsSuccess;

    [Benchmark]
    [BenchmarkCategory("Chain")]
    public bool Native_Chain()
        => new NativeResult<T>(_sample)
            .Map(static value => value)
            .Bind(static value => new NativeResult<T>(value))
            .Map(static value => value)
            .Value is T;

    // ---- a pipeline behavior over a generic TResponse: pass a success on, short-circuit a failure ----

    [Benchmark]
    [BenchmarkCategory("Behavior")]
    public async Task<bool> Class_Behavior()
        => (await ClassBehavior(ClassHandler, fail: false)).IsSuccess
            & (await ClassBehavior(ClassHandler, fail: true)).IsFailure;

    [Benchmark]
    [BenchmarkCategory("Behavior")]
    public async Task<bool> Struct_Behavior()
        => (await StateBehavior(StructHandler, fail: false)).IsSuccess
            & (await StateBehavior(StructHandler, fail: true)).IsFailure;

    [Benchmark]
    [BenchmarkCategory("Behavior")]
    public async Task<bool> Union_Behavior()
        => (await StateBehavior(UnionHandler, fail: false)).IsSuccess
            & (await StateBehavior(UnionHandler, fail: true)).IsFailure;

    private Task<ClassResult<T>> ClassHandler() => Task.FromResult(ClassResult<T>.Success(_sample));

    private Task<StructResult<T>> StructHandler() => Task.FromResult(StructResult<T>.Success(_sample));

    private Task<Result<T>> UnionHandler() => Task.FromResult(Result.Success(_sample));

    private Task<NativeResult<T>> NativeHandler() => Task.FromResult(new NativeResult<T>(_sample));

    private ValueTask<ClassResult<T>> ClassValueHandler() => ValueTask.FromResult(ClassResult<T>.Success(_sample));

    private ValueTask<StructResult<T>> StructValueHandler() => ValueTask.FromResult(StructResult<T>.Success(_sample));

    private ValueTask<Result<T>> UnionValueHandler() => ValueTask.FromResult(Result.Success(_sample));

    private ValueTask<NativeResult<T>> NativeValueHandler() => ValueTask.FromResult(new NativeResult<T>(_sample));

    // As 5.x: constrained to the base class, a failure made by a factory found once per type.
    private static async Task<TResponse> ClassBehavior<TResponse>(Func<Task<TResponse>> next, bool fail)
        where TResponse : ClassResult
    {
        if (fail)
            return ClassFailureOf<TResponse>.Create([NotFound]);

        var response = await next();
        return response.IsSuccess ? response : ClassFailureOf<TResponse>.Create(response.Errors);
    }

    // As the prototype: constrained to the interface, a failure made by its static abstract factory.
    private static async Task<TResponse> StateBehavior<TResponse>(Func<Task<TResponse>> next, bool fail)
        where TResponse : IResultState<TResponse>
    {
        if (fail)
            return TResponse.FromFailure(new Failure(NotFound));

        var response = await next();
        return response.IsSuccess ? response : TResponse.FromFailure(new Failure(response.Errors));
    }

}

/// <summary>Short runs, grouped by scenario: indicative numbers for a design choice, not a regression gate.</summary>
internal sealed class ShortConfig : ManualConfig
{
    public ShortConfig()
    {
        // In process: this BenchmarkDotNet can't build for a runtime it doesn't know (.NET 11).
        AddJob(Job.ShortRun.WithToolchain(InProcessEmitToolchain.Instance));
        AddLogicalGroupRules(BenchmarkLogicalGroupRule.ByCategory);
    }
}

/// <summary>A 64-byte value, to show what copying a large success costs a struct result.</summary>
public readonly record struct Large(long A, long B, long C, long D, long E, long F, long G, long H);

/// <summary>The 5.x result: a class holding its errors as an immutable array, with a class per value type.</summary>
public class ClassResult
{
    protected ClassResult(bool isSuccess, ImmutableArray<Error> errors)
    {
        IsSuccess = isSuccess;
        Errors = errors;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public ImmutableArray<Error> Errors { get; }
}

/// <inheritdoc cref="ClassResult"/>
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Benchmark")]
public sealed class ClassResult<TValue> : ClassResult
{
    private readonly TValue _value;

    private ClassResult(TValue value, bool isSuccess, ImmutableArray<Error> errors)
        : base(isSuccess, errors)
        => _value = value;

    public TValue Value => IsSuccess ? _value : throw new InvalidOperationException();

    public static ClassResult<TValue> Success(TValue value) => new(value, true, []);

    public static ClassResult<TValue> Failure(Error error) => new(default!, false, [error]);

    public static ClassResult<TValue> Failure(IReadOnlyList<Error> errors) => new(default!, false, [.. errors]);

    public ClassResult<TOut> Map<TOut>(Func<TValue, TOut> map)
        => IsSuccess ? ClassResult<TOut>.Success(map(_value)) : ClassResult<TOut>.Failure(Errors);

    public ClassResult<TOut> Bind<TOut>(Func<TValue, ClassResult<TOut>> bind)
        => IsSuccess ? bind(_value) : ClassResult<TOut>.Failure(Errors);
}

/// <summary>5.x's <c>ResultFactory</c>: the failure factory of a result type, found by reflection once per type.</summary>
internal static class ClassFailureOf<TResult>
    where TResult : ClassResult
{
    public static readonly Func<IReadOnlyList<Error>, TResult> Create = Build();

    private static Func<IReadOnlyList<Error>, TResult> Build()
        => typeof(TResult)
            .GetMethod(nameof(ClassResult<int>.Failure), [typeof(IReadOnlyList<Error>)])!
            .CreateDelegate<Func<IReadOnlyList<Error>, TResult>>();
}

/// <summary>A plain readonly struct result: the value and the errors, no union.</summary>
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Benchmark")]
public readonly struct StructResult<TValue> : IResultState<StructResult<TValue>>
{
    private readonly TValue _value;

    private StructResult(TValue value, bool isSuccess, ImmutableArray<Error> errors)
    {
        _value = value;
        IsSuccess = isSuccess;
        Errors = errors;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public ImmutableArray<Error> Errors { get; }

    public TValue Value => IsSuccess ? _value : throw new InvalidOperationException();

    public static StructResult<TValue> Success(TValue value) => new(value, true, []);

    public static StructResult<TValue> Failure(Error error) => new(default!, false, [error]);

    public static StructResult<TValue> FromFailure(Failure failure) => new(default!, false, failure.Errors);

    public StructResult<TOut> Map<TOut>(Func<TValue, TOut> map)
        => IsSuccess ? StructResult<TOut>.Success(map(_value)) : StructResult<TOut>.FromFailure(new Failure(Errors));

    public StructResult<TOut> Bind<TOut>(Func<TValue, StructResult<TOut>> bind)
        => IsSuccess ? bind(_value) : StructResult<TOut>.FromFailure(new Failure(Errors));
}

/// <summary>A C# 15 <c>union</c> declaration: the compiler stores the case as an <see cref="object"/>.</summary>
public union NativeResult<TValue>(TValue, Failure);

/// <summary>Map and Bind over the native union, by its switch.</summary>
public static class NativeResultExtensions
{
    public static NativeResult<TOut> Map<TIn, TOut>(this NativeResult<TIn> result, Func<TIn, TOut> map)
        => result switch
        {
            TIn value => new NativeResult<TOut>(map(value)),
            Failure failure => new NativeResult<TOut>(failure),
            _ => throw new InvalidOperationException(),
        };

    public static NativeResult<TOut> Bind<TIn, TOut>(this NativeResult<TIn> result, Func<TIn, NativeResult<TOut>> bind)
        => result switch
        {
            TIn value => bind(value),
            Failure failure => new NativeResult<TOut>(failure),
            _ => throw new InvalidOperationException(),
        };
}
