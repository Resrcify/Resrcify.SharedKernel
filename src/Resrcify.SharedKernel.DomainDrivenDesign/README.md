# Resrcify.SharedKernel.DomainDrivenDesign

`Resrcify.SharedKernel.DomainDrivenDesign` provides reusable DDD primitives and abstractions for entities, value objects, domain events, and aggregate roots.

## Table of Contents

- [Resrcify.SharedKernel.DomainDrivenDesign](#resrcifysharedkerneldomaindrivendesign)
  - [Table of Contents](#table-of-contents)
  - [What you get](#what-you-get)
  - [Prerequisites](#prerequisites)
  - [Install](#install)
    - [Option A: Project reference](#option-a-project-reference)
    - [Option B: NuGet package](#option-b-nuget-package)
  - [Core abstractions](#core-abstractions)
  - [Usage guide](#usage-guide)
    - [Aggregate root example](#aggregate-root-example)
    - [Domain event example](#domain-event-example)
    - [Value object example](#value-object-example)
    - [Single-value value objects](#single-value-value-objects)
  - [Related modules](#related-modules)

## What you get

- Interfaces from `Resrcify.SharedKernel.Abstractions.DomainDrivenDesign`:
    - `IAggregateRoot<TId>`
    - `IAuditableEntity`
    - `IDeletableEntity`
    - `IDomainEvent`
    - `ISingleValueObject<TSelf, TValue>` (a value object stored as its one value; see below)
- Primitives in `Primitives/`:
    - `AggregateRoot<TId>`
    - `Entity<TId>`
    - `DomainEvent`
    - `Enumeration<TEnum>`
    - `ValueObject`

## Prerequisites

- .NET 11 SDK.

## Install

### Option A: Project reference

```xml
<ProjectReference Include="..\path\to\Resrcify.SharedKernel.DomainDrivenDesign.csproj" />
```

### Option B: NuGet package

```xml
<PackageReference Include="Resrcify.SharedKernel.DomainDrivenDesign" Version="<latest>" />
```

CLI:

```powershell
dotnet add package Resrcify.SharedKernel.DomainDrivenDesign
```

## Core abstractions

- **Entity identity and equality** via `Entity<TId>`.
- **Aggregate consistency boundary** via `AggregateRoot<TId>`.
- **Event capture inside aggregates** via `RaiseDomainEvent(...)` and `GetDomainEvents()`.
- **Immutable value semantics** via `ValueObject`.
- **Smart-enum style values** via `Enumeration<TEnum>`.

## Usage guide

### Aggregate root example

```csharp
public sealed class Order
    : AggregateRoot<int>
{
    private readonly List<OrderItem> _items = [];

    public string CustomerId { get; private set; }

    public Order(
        int id,
        string customerId)
        : base(id)
    {
        CustomerId = customerId;
    }

    public void AddItem(
        string productId,
        int quantity)
    {
        var item = new OrderItem(productId, quantity);
        _items.Add(item);
        RaiseDomainEvent(new OrderItemAddedEvent(Id, item));
    }
}
```

### Domain event example

```csharp
public sealed class OrderItemAddedEvent
    : DomainEvent
{
    public int OrderId { get; }
    public OrderItem Item { get; }

    public OrderItemAddedEvent(
        int orderId,
        OrderItem item)
        : base(Guid.NewGuid())
    {
        OrderId = orderId;
        Item = item;
    }
}
```

### Value object example

```csharp
public sealed class Money
    : ValueObject
{
    public decimal Amount { get; }
    public string Currency { get; }

    public Money(
        decimal amount,
        string currency)
    {
        Amount = amount;
        Currency = currency;
    }

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return Amount;
        yield return Currency;
    }
}
```

### Single-value value objects

A value object that wraps one value (an id, a name, a code) and is stored as that value in one column implements
`ISingleValueObject<TSelf, TValue>`. The interface asks for what such a value object already has: `TValue Value` and
`static Result<TSelf> Create(TValue value)`. Adding it to the base list is the whole change:

```csharp
public sealed class PlayerId
    : ValueObject,
    ISingleValueObject<PlayerId, string>
{
    public const int MaxLength = 50;

    public string Value { get; }

    private PlayerId(string value)
        => Value = value;

    public static Result<PlayerId> Create(string value)
        => Result.Ensure(
            value,
            (v => !string.IsNullOrEmpty(v), DomainErrors.PlayerId.Empty),
            (v => v.Length <= MaxLength, DomainErrors.PlayerId.TooLong(value, MaxLength)))
            .Map(v => new PlayerId(v));

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return Value;
    }
}
```

The persistence convention in `Resrcify.SharedKernel.UnitOfWork` (`AddSingleValueObjectConversions`) then stores
every property of the type as `Value` and reads it back with `FromPersisted`, which by default is
`Create(value).Value`: a stored value is validated again, exactly as the hand-written
`HasConversion(x => x.Value, v => PlayerId.Create(v).Value)` did. A value object that should read stored values
differently implements `public static PlayerId FromPersisted(string value)` itself. There is no base class for it:
static members can't be inherited, and a value object keeps the base it has (`ValueObject`).

### Value objects as structs

A value object can be a `readonly record struct` instead of a `ValueObject` class. It is held inline (no object per
value) and compared by its fields without allocating, where `ValueObject`'s equality and hash go through
`GetAtomicValues()`: an iterator and a box per value, 40-144 B and 25-35 ns per `Equals` or `GetHashCode`, and
120-216 B per dictionary lookup (measured: `tests/Resrcify.SharedKernel.PerformanceTests`,
`ValueObjectShapeBenchmarks` and `ValueObjectEqualityBenchmarks`).

```csharp
public readonly record struct BattleSeed
    : ISingleValueObject<BattleSeed, int>   // or IValueObject for one of several fields
{
    public int Value { get; }

    private BattleSeed(int value)
        => Value = value;

    public static Result<BattleSeed> Create(int value)
        => value > 0
            ? new BattleSeed(value)
            : Result.Failure<BattleSeed>(DomainErrors.BattleSeed.NotPositive);

    public override string ToString()
        => Value.ToString(CultureInfo.InvariantCulture);
}
```

Make one a struct when all of these hold, else keep the class:

- **Small**: one value, or a few fields of 16-24 bytes in all. A struct is copied on every assignment, argument and
  return, and a `TSelf?` adds a flag: a 16-byte struct made nullable takes 24 bytes where a reference took 8, and an
  object holding several of them grows. Measure the objects that hold it, not only the value.
- **Never null as a meaning**: `null` stays possible only as `TSelf?`. The compiler finds every `is null`, `?.` and
  `ArgumentNullException.ThrowIfNull` that no longer applies (CS0037, CS0023, CA2264 are errors under
  `TreatWarningsAsErrors`).
- **A harmless `default`**: `default(TSelf)` exists without `Create` (a field not set, `FirstOrDefault`, an array). Pick
  structs whose `default` is a value nobody makes (`Guid.Empty` refused by `Create`, an id of 0 no unit has), or check
  `== default` where the old code checked `null`. A struct wrapping a `string` has a `null` `Value` by default: keep
  such value objects classes unless they are measurably hot.
- **No inheritance, no owned type**: EF Core maps an owned type only as a class; a struct is mapped by a value
  converter (`ISingleValueObject` and `AddSingleValueObjectConversions`, which converts struct properties and their
  `TSelf?` too) or as a complex type.
- **Keep `ToString()`**: a record struct prints `BattleSeed { Value = 5 }`; override `ToString()` to print what the class
  printed (`ValueObject` printed its atomic values joined by `", "`), so logs, keys and paths built from it don't change.
- **Same JSON**: `System.Text.Json` writes a record struct's public properties as it wrote the class's (`{"Value":5}`).
  It reads a struct without a public constructor as `default`, where it refused the class: map such values to
  primitives in contracts, as handler responses already do.

`Resrcify.SharedKernel.ArchitectureTesting`'s domain conventions find a struct value object through `IValueObject` (which every
`ISingleValueObject` is): it must be in a `ValueObjects` folder, `readonly`, and implement `IEquatable<TSelf>` (a
`record struct` does).

## Related modules

- `Resrcify.SharedKernel.UnitOfWork` consumes domain-event abstractions in outbox interceptors.
- `Resrcify.SharedKernel.Repository` uses aggregate-root constraints in repository contracts.
- `samples/Resrcify.SharedKernel.WebApiExample` demonstrates domain layer usage.