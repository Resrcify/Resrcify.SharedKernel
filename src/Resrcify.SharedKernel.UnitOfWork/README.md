# Resrcify.SharedKernel.UnitOfWork

`Resrcify.SharedKernel.UnitOfWork` provides transaction orchestration, save coordination, and outbox processing helpers built around Entity Framework Core.

## Table of Contents

- [Resrcify.SharedKernel.UnitOfWork](#resrcifysharedkernelunitofwork)
  - [Table of Contents](#table-of-contents)
  - [What you get](#what-you-get)
  - [Prerequisites](#prerequisites)
  - [Install](#install)
    - [Option A: Project reference](#option-a-project-reference)
    - [Option B: NuGet package](#option-b-nuget-package)
  - [Quick Start](#quick-start)
  - [Usage guide](#usage-guide)
    - [Complete unit of work](#complete-unit-of-work)
    - [Transactional scope](#transactional-scope)
    - [Persistence failures as results](#persistence-failures-as-results)
    - [Value object conversions](#value-object-conversions)
    - [Outbox table mapping](#outbox-table-mapping)
    - [Outbox serializer](#outbox-serializer)
    - [Wiring it up](#wiring-it-up)
    - [Interceptors from the container](#interceptors-from-the-container)
    - [Outbox processing job](#outbox-processing-job)
    - [Waking the outbox](#waking-the-outbox)
  - [Outbox lanes](#outbox-lanes)
  - [Migrations on start-up](#migrations-on-start-up)
  - [Quartz jobs](#quartz-jobs)
    - [Interval jobs](#interval-jobs)
    - [Cron jobs](#cron-jobs)
    - [Command jobs](#command-jobs)
    - [Job heartbeats and liveness](#job-heartbeats-and-liveness)
  - [Related modules](#related-modules)

## What you get

- `IUnitOfWork` contract in `Resrcify.SharedKernel.Abstractions.UnitOfWork`.
- EF Core-backed `UnitOfWork<TDbContext>` implementation, with `TryCompleteAsync` returning a concurrency conflict,
  a broken constraint (unique, foreign key, not null, check, too long) or a serialization failure as a `Result`
  (`PersistenceErrors`).
- Outbox/background-job helpers in `BackgroundJobs/`: the outbox job (draining a backlog in one run), its lanes,
  `OutboxWakeUp`, and Quartz helpers (`AddIntervalJob`, `AddCronJob`, `CommandJob`, `AsyncCommandJob`, job heartbeats and a liveness check).
- Interceptors for domain events and auditable/deletable entities, registrable in the container
  (`AddEntityInterceptors`, `AddOutboxInterceptor`).
- `AddMigrationsOnStartup<TDbContext>(configuration)`: migrations applied while the host starts.
- `AddSingleValueObjectConversions(assemblies)`: one EF Core convention instead of a `HasConversion` per value
  object property.
- On PostgreSQL, `Resrcify.SharedKernel.UnitOfWork.Postgres` sets the DbContext up in one call.

### Packages that come with it

`Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational`, `Quartz` (the outbox job and the Quartz
helpers) and `Microsoft.Extensions.Diagnostics.HealthChecks` are dependencies of this package, at least at the versions
it was built against (NuGet refuses a lower one at restore). The service references its database provider (or
`Resrcify.SharedKernel.UnitOfWork.Postgres`, which brings Npgsql's), and one of these only to move it higher.

## Prerequisites

- .NET 11 SDK.
- An EF Core database provider in the consuming project (EF Core and Quartz come with the package).

## Install

### Option A: Project reference

```xml
<ProjectReference Include="..\path\to\Resrcify.SharedKernel.UnitOfWork.csproj" />
```

### Option B: NuGet package

```xml
<PackageReference Include="Resrcify.SharedKernel.UnitOfWork" Version="<latest>" />
```

CLI:

```powershell
dotnet add package Resrcify.SharedKernel.UnitOfWork
```

## Quick Start

```csharp
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.UnitOfWork.Primitives;

services.AddScoped<IUnitOfWork, UnitOfWork<AppDbContext>>();
```

## Usage guide

### Complete unit of work

```csharp
public sealed class CompanyService(
    IUnitOfWork unitOfWork)
{
    public async Task SaveAsync(
        CancellationToken cancellationToken)
    {
        await unitOfWork.CompleteAsync(cancellationToken);
    }
}
```

### Transactional scope

```csharp
await unitOfWork.BeginTransactionAsync(
    isolationLevel: IsolationLevel.ReadCommitted,
    commandTimeout: TimeSpan.FromSeconds(30),
    cancellationToken: cancellationToken);

try
{
    await unitOfWork.CompleteAsync(cancellationToken);
    await unitOfWork.CommitTransactionAsync(cancellationToken);
}
catch
{
    await unitOfWork.RollbackTransactionAsync(cancellationToken);
    throw;
}
```

A transaction begun this way can't be used with a retrying execution strategy (`EnableRetryOnFailure`): EF Core
refuses it. `CompleteAsync` outside a transaction, and `ExecuteInTransactionAsync`, run under the strategy.

Or let `ExecuteInTransactionAsync` own the begin / save / commit / rollback / dispose
cycle — the operation, its `SaveChanges`, and the commit all succeed together or the
whole transaction is rolled back:

```csharp
await unitOfWork.ExecuteInTransactionAsync(
    async token =>
    {
        // mutate tracked entities; everything here commits atomically
    },
    cancellationToken: cancellationToken);
```

Under a retrying strategy a transient failure (a deadlock, a serialization failure, a dropped connection, a failed
commit) runs the operation again on a cleared change tracker. That is only safe when the operation's entities are all
its own: when the DbContext tracked entities **before** the call, the failure is thrown instead (an
`InvalidOperationException` holding it), since a retry would lose them and still report success. Load what the
operation changes inside it.

Called while a transaction is already open (a command sent from a domain event handler the outbox runs), it joins
that transaction on a savepoint. A failure undoes the operation's work in the database and in the change tracker (rows
it inserted are untracked, rows it updated or deleted read again). It runs at the open transaction's isolation level
and throws when asked for a stricter one. A command timeout of `TimeSpan.Zero` or `Timeout.InfiniteTimeSpan` means no
timeout.

`ExecuteAsync(operation)` runs an operation without a transaction of its own and, when it fails (a failed result or an
exception), undoes in the change tracker what it changed and drops the domain events it raised, so a later save in the
scope doesn't save half of it; the mediator's unit-of-work behavior sends every command through it.

### Persistence failures as results

`TryCompleteAsync` saves like `CompleteAsync` and returns, instead of throwing, the failures a caller can answer
(`PersistenceErrors`; match on `Code`):

| Exception | Error | Type |
|---|---|---|
| `DbUpdateConcurrencyException` (a row changed since it was read) | `Persistence.Concurrency` | `Conflict` |
| `SQLSTATE 23505` (a unique constraint) | `Persistence.UniqueViolation` | `Conflict` |
| `23503` (a foreign key), or `23001` (an `ON DELETE RESTRICT` key, EF Core's `DeleteBehavior.Restrict`) | `Persistence.ForeignKeyViolation` | `Conflict` |
| `23502` (a `NOT NULL` column left empty) | `Persistence.NotNullViolation` | `Validation` |
| `23514` (a check constraint) | `Persistence.CheckViolation` | `Validation` |
| `22001` (a string longer than its column) | `Persistence.ValueTooLong` | `Validation` |
| `40001` (a serialization failure), outside a transaction | `Persistence.SerializationFailure` | `Failure` (transient) |
| `40P01` (a deadlock), outside a transaction | `Persistence.Deadlock` | `Failure` (transient) |

The constraint violations (all but the unique one) name what was broken in the message, when the driver reports it:
`A value the database requires is missing (table "Members", column "Nickname").`, `The data refers to data that
doesn't exist, or other data still refers to it (constraint "FK_Members_Shards_ShardId", table "Members").`. The names
are read from `Exception.Data` (`ConstraintName`, `TableName`, `ColumnName`), where Npgsql's `PostgresException` puts
them; never a value (PostgreSQL's detail, which holds the row's data, isn't read). PostgreSQL names no column for
`22001`. So match on `Code`, not on the whole error. A `Validation` answers 400 and a `Conflict` 409 through the Web
package's problem details, where the exception would have been a 500.

Anything else still throws. After a refused save the pending changes are discarded (and their events dropped), so
the scope's next save doesn't send them again: read the data again to retry. The `SQLSTATE` is read from the BCL's
`DbException.SqlState`, anywhere among the exception's causes (under `DbUpdateException`,
`RetryLimitExceededException`, or the `InvalidOperationException` a non-retrying Npgsql strategy wraps a transient
failure in), so no provider is referenced. `Persistence.Concurrency` is a `Conflict` to an HTTP caller, but
`Error.IsTransient()` counts it as transient, so the message bus retries it in a new scope. A serialization failure or a
deadlock **inside** a transaction throws: it aborted the whole transaction, so only the transaction's owner can try
again (`ExecuteInTransactionAsync` under a retrying strategy does). The mediator's unit-of-work behavior uses it when
asked (`cfg.ConfigureUnitOfWork(uow => uow.ReturnPersistenceFailures = true)`), returning the failure as the
command's result. On PostgreSQL, `HasPostgresRowVersion()` (the Postgres package) gives an entity a concurrency token.

### Value object conversions

A single-value value object (an id, a name, an ally code) used to need a conversion on every property of its type:

```csharp
builder.Property(x => x.PlayerId)
    .HasConversion(x => x.Value, v => PlayerId.Create(v).Value)
    .HasMaxLength(PlayerId.MaxLength);
```

Opt the type in by implementing `ISingleValueObject<TSelf, TValue>` (Abstractions): a value object with the usual
`Value` and `public static Result<PlayerId> Create(string value)` needs nothing else. Then add the convention once, in
the context, and drop the `HasConversion` calls (keep the rest of each line):

```csharp
public sealed class PlayerId
    : SingleValueObject<PlayerId, string>,   // or ValueObject: the convention maps both
    ISingleValueObject<PlayerId, string>
{ ... }   // unchanged

protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    => configurationBuilder.AddSingleValueObjectConversions(typeof(PlayerId).Assembly);

builder.Property(x => x.PlayerId)
    .HasMaxLength(PlayerId.MaxLength);   // a property with nothing else to say needs no line at all
```

A module's context (an app hosting modules) converts its own value objects only, with a filter
(`AddSingleValueObjectConversions(typeFilter, assemblies)`, 5.1.0):

```csharp
protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    => configurationBuilder.AddSingleValueObjectConversions(
        type => type.Namespace?.StartsWith("Shop.Orders", StringComparison.Ordinal) == true,
        typeof(OrderId).Assembly);
```

Every property of an opted-in type gets `SingleValueObjectConverter<TSelf, TValue>`: nullable ones, keys, composite
and alternate keys, foreign keys, indexed ones, and those of owned and complex types. Switching changes nothing a
service can see, and the tests prove it against the hand-written conversions (`SingleValueObjectConventionExtensionsTests`):

- **the model is the same**: the migrations differ finds no difference and the model snapshot `dotnet ef migrations
  add` would write is identical, on PostgreSQL and SQLite (column types, lengths, nullability, keys, indexes, foreign
  keys, value generation, comparers), so switching needs **no migration**;
- **queries are the same**: the same SQL for `==`, `Equals`, `== null`, `Contains` over a list of value objects,
  owned and complex properties, navigations, ordering and `Include`, and the same rows;
- **change tracking is the same**: an equal value object (another instance) is no change, another value is (EF Core
  compares every converted property through the value object's `Equals`: a `ValueObject` allocates for each
  comparison, a `SingleValueObject` or a struct does not; see the DomainDrivenDesign README);
- **reads are the same**: `FromPersisted`, by default `Create(value).Value`, so a stored value that no longer
  validates throws the same `InvalidOperationException` while the row is read.

A value object can read stored values its own way by implementing `public static TSelf FromPersisted(TValue value)`
(e.g. without validating); reads then differ from `Create(v).Value`, which is the point. Types that don't implement
the interface are left alone, and a property's own `HasConversion` still wins (keep one that, say, stores `null` as
`0`). Not covered: elements of a primitive collection (`PrimitiveCollection(...)`): keep their
`ElementType(e => e.HasConversion(...))`.

A value object can be a `readonly record struct` implementing `ISingleValueObject` (when it should be one: the
DomainDrivenDesign README's "Value objects as structs"). The convention converts it as it converts a class, and its
`TSelf?` properties too (null stored as `NULL`): a struct key, foreign key and nullable property map to the same columns
as the class did, so turning a class into a struct needs no migration (`SingleValueObjectConventionExtensionsStructTests`).

**Compiled models** (`dotnet ef dbcontext optimize`, then `options.UseModel(AppDbContextModel.Instance)`) work with
the convention, and `SingleValueObjectConventionExtensionsCompiledModelTests` proves it: it generates the compiled model
with EF Core's own generator (the one `optimize` calls), compiles and loads it, and compares it with the model the
context builds at run time: the same converters, the same SQL (SQLite and PostgreSQL), the same rows, `Find`, writes
read back, change tracking and the failure on a stored value that no longer validates.

- By default the compiled model creates the converter with `new SingleValueObjectConverter<X, TValue>()`.
- `--native-aot` (and so `--precompile-queries`, which needs it) writes each conversion out as C# in the service's
  assembly: `((ISingleValueObject<X, TValue>)v).Value` and `SingleValueObjectConverter.FromPersisted<X, TValue>(v)`,
  both public. EF Core 10.0 itself can't build the NativeAOT model's relational model for an owned type sharing its
  owner's table when the table has an index ("Sequence contains no elements"), with hand-written conversions as much
  as with the convention; the tests run that variant on the model without the owned type.
- Precompiled queries weren't run end to end in the tests: their generator is experimental (`EF9100`) and internal API
  (`EF1001`). They read through the same generated conversion, which now compiles.

### Outbox table mapping

Map the `OutboxMessage` table from `OnModelCreating`. The configuration adds a
composite index on `(ProcessedOnUtc, OccurredOnUtc)` that backs the polling query
(`WHERE ProcessedOnUtc IS NULL ORDER BY OccurredOnUtc`) on every relational provider:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.ApplyOutboxMessageConfiguration();
}
```

Pass `schema` to place the table outside the provider's default schema (the schema
is created automatically by migrations / `EnsureCreated`):

```csharp
modelBuilder.ApplyOutboxMessageConfiguration(schema: "messaging");
```

On providers that support them, use the index hook to add covering columns and a
partial filter so the query is served entirely from a compact index. For PostgreSQL:

```csharp
modelBuilder.ApplyOutboxMessageConfiguration(
    tableName: "OutboxMessages",
    schema: "messaging",
    configureUnprocessedIndex: index => index
        .IncludeProperties("Type", "Content")
        .HasFilter("\"ProcessedOnUtc\" IS NULL"));
```

### Outbox serializer

One `IOutboxSerializer` strategy serializes events on the write side (interceptor)
and deserializes them on the read side (job). `SystemTextJsonOutboxSerializer` is built in
and embeds the concrete type in the payload. Create one instance and share it so the two
sides cannot drift apart. (The Newtonsoft.Json serializer was removed in 4.0; SharedKernel
no longer depends on Newtonsoft.Json.)

### Wiring it up

`AddOutboxProcessing` registers the read side (unit of work, serializer, Quartz job). It reads with the registered
`IOutboxSerializer`, the one the interceptor writes with:

- `AddOutboxProcessing<AppDbContext>()` or `AddOutboxProcessing<AppDbContext>(options => ...)`, without a serializer,
  uses the registered one (on PostgreSQL, `AddPostgresDbContext(... WithOutbox())` registers it), or registers
  `SystemTextJsonOutboxSerializer` when none is;
- a serializer passed in is registered when none is; when one is, it must be that instance or of its type, or
  `AddOutboxProcessing` throws `InvalidOperationException` (it used to ignore it, and the jobs read with the other one).

Without the Postgres package, add the `InsertOutboxMessagesInterceptor` to the `DbContext` yourself, passing the
**same** serializer instance (or let the container build it, see [Interceptors from the container](#interceptors-from-the-container)):

```csharp
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Interceptors;
using Resrcify.SharedKernel.UnitOfWork.Outbox;

var outboxSerializer = new SystemTextJsonOutboxSerializer();

services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(connectionString)
    .AddInterceptors(new InsertOutboxMessagesInterceptor(outboxSerializer)));

services.AddOutboxProcessing<AppDbContext>(
    outboxSerializer,
    options => options.Retries = options.Retries with { MaxAttempts = 3 });

// Quartz hosts the registered job.
services.AddQuartz();
services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);
```

### Interceptors from the container

An interceptor made with `new` reads the system clock unless handed one. Registered in the container, each is
built with the registered `TimeProvider` (and the outbox one with the registered serializer, insert strategy and
`IOutboxSaveObserver`s), once, for every context:

```csharp
services.AddEntityInterceptors();                 // auditable + soft delete
services.AddOutboxInterceptor();                  // SystemTextJsonOutboxSerializer unless one is registered
services.AddDbContext<AppDbContext>((provider, options) => options
    .UseNpgsql(connectionString)
    .AddSaveChangesInterceptors(provider));       // withOutbox: false for a context without the outbox table
```

The constructors are unchanged, so `new` still works. On PostgreSQL `AddPostgresDbContext` does all of this.

Under a retrying execution strategy (`EnableRetryOnFailure`), an insert strategy that writes the messages itself
(`PostgresOnConflictOutboxInsertStrategy`, in the Postgres package) needs a transaction around the save, which the strategy allows only inside
its own execution: save through `IUnitOfWork` (`CompleteAsync` and `ExecuteInTransactionAsync` run under it), or run
the save with `context.Database.CreateExecutionStrategy().ExecuteAsync(...)`. A `DbContext.SaveChangesAsync()` of
domain events called directly throws an `InvalidOperationException` that says so, before anything is written.

### Outbox processing job

The job reads a batch with a no-tracking projection (served by the covering index).
Each message is then handled in its **own DI scope and transaction** (via
`IUnitOfWork.ExecuteInTransactionAsync`): publishing the event and marking the
message processed commit together, so the message is only marked done if everything
its handlers persisted commits as well. Because every message gets a fresh scope, the
job never shares (or clears) a `DbContext` change tracker with other work. A handler
that throws does not abort the batch — the failure is written to the `Error` column,
`RetryCount` is incremented and `NextAttemptOnUtc` is set to when its next try is due, which every instance waits out.
When its last try fails (`Retries`' attempts, or `TransientRetries`' for a transient failure, see below; or its
lane's), the message **gives up**:
its `ProcessedOnUtc` is set to `OutboxMessage.GivenUpProcessedOnUtc` (9999-12-31) and `Error` starts with
`Gave up at <time> after <n> tries.`. That takes it out of the unprocessed rows (and their index), so the polls no
longer read past it, and the cleanup keeps it for inspection. To see and try again the messages that gave up,
`IOutboxAdministration<TDbContext>` (Abstractions; `OutboxAdministration<TDbContext>`, scoped, registered with the
outbox) lists them, retries or deletes one or all; the **Resrcify.SharedKernel.Web** package maps it to admin
endpoints (`app.MapOutboxAdministration<AppDbContext>()`).
By hand: `UPDATE "OutboxMessages" SET "ProcessedOnUtc" = NULL, "RetryCount" = 0 WHERE "Id" = '<id>'`.

A run **drains a backlog**: while a batch comes back full it reads the next one, so 70 waiting messages with a batch
of 20 are handled in one run (four reads) instead of four runs. It stops starting batches after 80% of the trigger's
interval (`ProcessInterval`; a batch already started finishes), so a run ends before the next trigger is due.
A quiet outbox costs one query per run, as before. A message that fails in a run is not read again in that run.

**Retries back off**, in the job as in the lanes, by a `RetrySchedule` (Abstractions): a failed message waits
`Retries.FirstDelay` (5 s) before its next try, then twice as long each time (10 s, 20 s, …), up to `Retries.MaxDelay`
(5 min), so a handler failing through an outage of a
few minutes (a downstream service down) doesn't spend its tries in the first minute of it. The job
reads only the messages that are due (`NextAttemptOnUtc` passed or empty); the wait is a minimum, the try comes with
the first run (or wake-up) after it. That filter is a residual one on the unprocessed rows the partial index
(`IX_OutboxMessages_Unprocessed`, `ProcessedOnUtc IS NULL`) narrows the read to, as the lanes' read: no migration.
Set them with `AddOutboxProcessing<AppDbContext>(outbox => outbox.Retries = new RetrySchedule(3,
TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5)))` (or `AddProcessOutboxMessagesJob`'s `retries`); a `FirstDelay` of
`TimeSpan.Zero` tries again at the next run, as before 4.3.0. Every count is attempts, the first one included.

**A transient failure gets more tries** than any other, in the job as in the lanes: `TransientRetries` (12 attempts,
about 30 minutes of an outage with the default delays, or `Retries`' attempts when that is higher) against
`Retries` (3 attempts, which the backoff alone spends in about a minute: 5 s and 10 s are shorter than a 20 s run
interval). A failure is transient when another try may pass, as the container's `ITransientFailureClassifier`
(Abstractions) tells: a `TransientFailureException` (Results; e.g. a handler's `result.ThrowIfTransient()`), a
cancellation or timeout, a transient database failure or a concurrency conflict, an HTTP request that got no answer or a
408, 429 or 5xx, anywhere among the exception's causes, or what a registered `ITransientFailureRule` calls transient
(the Web package's `AddResultResilience` adds one for its timeouts and open circuits; a service adds its own with
`services.AddTransientFailureRule(...)`). Any other failure (a handler's bug, a 400)
gives up at its `Retries.MaxAttempts`th try, and at once when transient retries took the message past it (a message that
failed 5 times through an outage, then once on a bug, gives up on that 6th try). The jobs read, and the backlog monitor
counts as waiting, every message under the higher limit. Left unset, `TransientRetries` is `Retries` with the higher of
12 and its attempts, so a service that gave `Retries` more than 12 attempts gives a transient failure as many tries;
set with fewer attempts than `Retries`, registration throws. Set them equal to give every failure the same tries, as
before 4.3.0:

```csharp
services.AddOutboxProcessing<AppDbContext>(outbox => outbox.TransientRetries = outbox.Retries);
services.AddOutboxLanes<AppDbContext>(lanes => lanes.TransientRetries = lanes.Retries);
// Or, registering the job on the Quartz builder:
var retries = new RetrySchedule(3, TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5));
quartz.AddProcessOutboxMessagesJob<AppDbContext>(retries: retries, transientRetries: retries);
```

**Failed tries are logged** (category `Resrcify.SharedKernel.UnitOfWork.Outbox`), by the job and the lanes alike: each
failed try once, at `Warning` when another try may pass (the transient rule above) and at `Error` otherwise, as
`Outbox message {MessageId} ({EventType}, {DbContext}) failed try {Attempt} of {MaxRetryCount}; the next try waits
{RetryDelay}: {Error}`, where `{MaxRetryCount}` is the tries this failure gets (12 for a transient one, 3 for any other
by default); the last one as the give-up, at `Error`: `... gave up after try {Attempt} ({FailureKind} failures get
{MaxRetryCount} tries); it is kept as poison: {Error}`, `{FailureKind}` being `transient` or `non-transient`.
The exception goes with the line, with its stack, unless something logged it already on
its way out (Results' `LoggedExceptions`, e.g. the mediator's unit-of-work behavior around a command the handler sent):
then the line names its type and message only.

### Waking the outbox

`OutboxWakeUp<TDbContext>` (registered with the job and the lanes) runs the processing job now (Quartz
`TriggerJob`) and lets every lane poll now; polling stays the safety net. Wake-ups coalesce: while a triggered run
hasn't started, another wake-up doesn't queue one more. On PostgreSQL, `WithOutboxWakeUp()` (the Postgres package)
calls it when a save commits outbox messages, through a `NOTIFY`; anything else can call `WakeAsync()` too. An
`IOutboxSaveObserver` registered in the container is told whenever a save wrote outbox messages.

In tests, `await wakeUp.DrainAsync()` wakes the outbox until no unprocessed message is due: every message saved so
far, and every one its handlers saved in turn, was processed or gave up (a message waiting for a later try, after a
failed one, isn't waited for: advance the clock, or set `Retries = new RetrySchedule(3, TimeSpan.Zero, TimeSpan.Zero)`
in the test host). It throws a `TimeoutException` when messages are still due after the timeout (30 s by default), e.g.
when the host doesn't process the outbox.

### Cleaning up processed messages

Processed messages are deleted after **7 days** by an hourly job (`CleanupOutboxMessagesJob`), in batches of 5,000,
so the outbox table and its indexes don't grow forever. Messages not processed yet, and messages that gave up (their
`ProcessedOnUtc` is 9999-12-31, never before the cutoff), are kept. `AddOutboxProcessing` (`OutboxOptions.ProcessedRetention`, a `TimeSpan`) and
`AddProcessOutboxMessagesJob` (`processedRetention`) add it; `TimeSpan.Zero` turns it off.

### Outbox lanes

Some events take long to handle. A scatter-gather event, for example, waits for replies from another
service. In the regular outbox job, which processes messages one at a time, such an event would hold up
every message behind it. An **outbox lane** moves those event types out of the regular job:

- **Registering a type.** Register an `IOutboxLaneEvent` singleton per event type
  (`services.AddSingleton<IOutboxLaneEvent>(new OutboxLaneEvent("reports", typeof(ReportRequested)))`). The message bus
  (`Resrcify.SharedKernel.MessageBus`, `AddScatterGather`) does this for you: every event that has an
  `IScatterGatherHandler` goes in its `scatter-gather` lane.
- **Stable IDs.** While a message is processed, `IOutboxMessageContext` (from `Resrcify.SharedKernel.Abstractions`)
  gives its handlers IDs that are the same on every retry of that message; the message bus uses them as the message
  IDs of the integration events a handler publishes, so subscribers can skip a repeat.
- **The regular job** skips lane event types, and keeps processing everything else in order.
- **Each lane** runs in a background service, with up to `MaxConcurrency` of its messages in flight. It
  polls every `PollInterval`, and at once when one of its messages finishes (so the freed slot takes the next) or the
  outbox is woken (`OutboxWakeUp`). A message another instance holds is looked at again at the next poll.
- **Processing is the same as the regular job:** own scope and transaction, publish, mark processed, and
  record the failure (logged the same way) and retry by `Retries`, or `TransientRetries` for a transient failure (the
  lane options of the same names: 3 and 12 attempts, 5 s doubling up to 5 min, by default). The options apply to every lane of the context.
- **Tracing:** every processed message, by the regular job or a lane, gets a span on
  `OutboxDiagnostics.ActivitySourceName`; whatever its handlers do (database, HTTP, bus sends) runs inside it.

`AddOutboxProcessing` runs the lanes with defaults (8 at a time, a 2 s poll). Tune them, or add them next
to a directly registered outbox job, with:

```csharp
services.AddOutboxLanes<AppDbContext>(lanes =>
{
    lanes.MaxConcurrency = 8;
    lanes.Claim = PostgresOutboxLaneClaim.Instance;   // UnitOfWork.Postgres; safe with several instances (the default with WithOutbox())
});
```

A lane message holds a database connection and an open transaction while it is handled, so
`MaxConcurrency` also bounds the connections a lane uses. On PostgreSQL, `PostgresOutboxLaneClaim` (UnitOfWork.Postgres) locks
the message row (`FOR UPDATE SKIP LOCKED`) for that transaction, so another instance skips it instead
of processing it twice.

## Migrations on start-up

```csharp
services.AddMigrationsOnStartup<AppDbContext>(configuration);   // when Migrations:Run is true
```

A hosted service applies the pending migrations (`MigrateAsync`) in `IHostedLifecycleService.StartingAsync`, which
the host calls before it starts any hosted service: the web server, Quartz and the outbox lanes start on the migrated
schema. `Migrations:Run` is read when the host starts (missing or empty is `false`; anything but `true`/`false` fails
the start), so a value a test host adds counts. A failed migration is logged (Critical) and fails the start, rather
than serving on the old schema. Nothing is built during registration. Several instances starting at once are safe:
EF Core 9+ locks the database around `Migrate` (Npgsql: `LOCK TABLE "__EFMigrationsHistory" IN ACCESS EXCLUSIVE
MODE`), so a second instance waits and finds the migrations applied. EF Core creates the database and the history
table *before* it takes that lock, so instances starting together on a database that doesn't exist yet can collide
there (measured on PostgreSQL 18: `42P04 database "…" already exists` from `NpgsqlDatabaseCreator.CreateAsync`, about
one instance in 200 when 8 start at once). An instance whose migration fails because something already exists
(`SQLSTATE` 42P04, 42P06, 42P07, 42710 or 23505) logs a Warning and migrates again, up to 5 tries, waiting 0.2, 0.4,
0.8 and 1.6 s on the `TimeProvider`; that is what a restart would do, sooner, since `MigrateAsync` creates only what's
missing and applies, under the lock, only what nobody applied. Any other failure, or the fifth, fails the start. It
replaces `ApplyMigrations<T>()` (removed in 4.0), which built a second service provider during registration and
migrated synchronously before logging was up.

A database that is still starting (a pod rolled out with its database, a container that is up before its server is)
is waited for first: the service opens a connection, and while that fails with a transient database error (Npgsql's
`57P03 the database system is starting up`, a refused connection: `DbException.IsTransient`) it tries again every 2 s,
up to 60 tries, on the `TimeProvider`, logging the wait once (Information) and when the database answers. A
non-transient failure (a wrong password) ends the wait at once, and after the last try the migration runs anyway, so
either fails the start with the database's own error, as before.

## Quartz jobs

### Interval jobs

```csharp
services.AddQuartz(quartz => quartz
    .AddJobHeartbeats()
    .AddIntervalJob<UpdateAllShardMembersJob>(TimeSpan.FromHours(6), startAfter: TimeSpan.FromMinutes(2))
    .AddIntervalCommandJob<RequestShardMemberRankSyncCommand>(TimeSpan.FromMinutes(1)));
```

`AddIntervalJob<TJob>(interval, startAfter = 30 s)` registers the job under its type name
(`IntervalJobSetup.JobKeyFor<TJob>()`; a generic job's type arguments follow a dash, as in
`ProcessOutboxMessagesJob-ShardDbContext`) with a trigger repeating every `interval`, first `startAfter` after the
scheduler is built, on the container's `TimeProvider`. Runs never overlap (the job is registered as `DisallowConcurrentExecution`; mark the class too,
so it says so where it is written). It replaces a `*JobSetup` class per job.

In an app hosting modules (5.1.0, the Web package's `AddModules`), the interval and cron jobs, command jobs included, are
scheduled only when a listed module owns them (a command job: its command), so a module the app doesn't list runs no
jobs, wherever they are registered.

### Cron jobs

```csharp
services.AddQuartz(quartz => quartz
    .AddJobHeartbeats()
    .AddCronJob<UpdateShardsWithRotatingPayoutsJob>("0 0/15 * * * ?")          // every 15 minutes
    .AddCronCommandJob<ProcessUnitChangesCommand>("0 0 16 * * ?")                // 16:00 UTC every day
    .AddCronJob<SendDailyDigestJob>("0 0 8 * * ?", TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm")));
```

`AddCronJob<TJob>(cronExpression, timeZone = UTC)` is the cron counterpart of `AddIntervalJob`:
the same key (`IntervalJobSetup.JobKeyFor<TJob>()`), runs that never overlap, and a trigger starting when the
scheduler is built (read from the registered `TimeProvider`), first firing at the expression's next time. The
expression is a Quartz one (seconds first: `"0 0/15 * * * ?"`), read in UTC unless a zone is given (so a schedule
doesn't follow the host's zone or its daylight saving time); one that doesn't parse or never fires throws an
`ArgumentException` at registration. A fire missed while the scheduler was busy or down fires once as soon as it can
(Quartz's default). `AddCronCommandJob<TCommand>` / `AddCronCommandJob<TCommand, TResponse>` send a `new TCommand()`
with `SendCommandJob`, as `AddIntervalCommandJob` does. The liveness check judges a cron job by the fire that is due
(a nightly job isn't stalled at noon), as for any cron trigger.

### Command jobs

Most jobs send one command. `AddIntervalCommandJob<TCommand>` (or `AddCronCommandJob<TCommand>`) needs no job class at all (`SendCommandJob<TCommand>`
sends a `new TCommand()`); a job that builds its command derives from `CommandJob<TCommand>` (or
`CommandJob<TCommand, TResponse>`) and overrides `CreateCommand(context)`. The one-type forms take a command answering a
plain `Result` (an `ICommand`); a command answering a value names its result: `AddIntervalCommandJob<CountCommand,
Result<int>>(...)`, `CommandJob<CountCommand, Result<int>>`. Passing an `ICommand<int>` to a one-type form is a compile
error (a `Result<int>` is not a `Result`).

A command without a parameterless constructor (a record whose parameters are all optional, so `new()` can't make it), or
one built from services, takes the overloads with a `createCommand` factory: `AddIntervalCommandJob<TCommand>(interval,
createCommand, startAfter)`, `AddCronCommandJob<TCommand>(cronExpression, createCommand, timeZone)`, and their `<TCommand, TResponse>` forms. The factory, a `Func<IServiceProvider, TCommand>`, is called on
every run with that run's DI scope (Quartz builds the job in a scope of its own per run), so it can read a
`TimeProvider` or a scoped service. The job's key is the one the `new()` overload gives (`SendCommandJob-<command>`), so
moving to the factory doesn't rename the job. A command type has one factory: registering a second one, with either
helper, throws `InvalidOperationException` at registration.

```csharp
services.AddQuartz(quartz => quartz
    .AddCronCommandJob<ProcessPayoutCyclesCommand>(
        "0 0/15 * * * ?",
        provider => new ProcessPayoutCyclesCommand(provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime)));
```

Every command job:

- logs a failed result with its errors at `Warning`, transient or not: a scheduled run has no caller to hand its
  failure to, and production logs at `Warning`, so a `NotFound` or `Validation` failure must not drop to
  `Information` (an endpoint's and the mediator's expected answers still do); the trigger keeps its schedule;
- lets a cancellation (shutdown, an interrupt) through;
- logs any other exception at `Error` and throws it as a `JobExecutionException` (what Quartz expects from a job):
  listeners and Quartz's telemetry see the failed run, and the trigger keeps its schedule (no refire). The services'
  jobs either swallowed the exception after logging it (Quartz never knew) or let it out raw (Quartz logged it as an
  unhandled error).

A job that does something with the command's answer (reports a count, records a stamp) overrides
`OnSucceededAsync(context, response, cancellationToken)`, called with the response of a command that succeeded, and
only then (a failed result is logged, as above). An exception it throws
is logged at `Error` and thrown as a `JobExecutionException`, as one from the send; a cancellation passes through.

```csharp
internal sealed class PurgeLogsJob(ISender sender, ILogger<PurgeLogsJob> logger)
    : CommandJob<PurgeLogsCommand, Result<int>>(sender, logger)
{
    protected override PurgeLogsCommand CreateCommand(IJobExecutionContext context)
        => new();

    protected override ValueTask OnSucceededAsync(IJobExecutionContext context, Result<int> response, CancellationToken cancellationToken)
    {
        context.Result = response.Value;   // the purged count, for a listener
        return ValueTask.CompletedTask;
    }
}
```

`IntervalJobSetup.CommandJobKeyFor<TCommand>()` (and `<TCommand, TResponse>`) is the key the command job sending that
command is scheduled under, whichever overload scheduled it: what a test pauses or triggers, or an operator's tool
names, without spelling `SendCommandJob-<command>` itself. `JobKeyFor<TJob>()` is a job class's.

Quartz keeps the job's own runs from overlappingQuartz keeps the job's own runs from overlapping (`DisallowConcurrentExecution`), but not a run of its command sent
from elsewhere: an endpoint that runs the job on demand sends the command straight through the mediator. Make the
command an `INonConcurrentRequest` (Abstractions; the Mediator package's standard set runs it one at a time), and the
scheduled run and the on-demand one never overlap within an instance.

A job that reads first and may have nothing to send derives from `AsyncCommandJob<TCommand>` (or
`AsyncCommandJob<TCommand, TResponse>`; `TCommand` is a class) and overrides `CreateCommandAsync(context, ct)`, which
returns the command or `null`. A `null` skips the run: it is logged at `Debug` and ends normally, so the job's
heartbeat is fresh and the liveness check sees a healthy job. An exception or a cancellation while the command is made
is handled as one from the send. Quartz builds the job in a scope of its own per run, so it can take repositories:

```csharp
[DisallowConcurrentExecution]
internal sealed class AddPlayersJob(
    ISender sender,
    ILogger<AddPlayersJob> logger,
    ITournamentRepository tournaments)
    : AsyncCommandJob<AddPlayersCommand>(sender, logger)
{
    protected override async ValueTask<AddPlayersCommand?> CreateCommandAsync(
        IJobExecutionContext context,
        CancellationToken cancellationToken)
        => await tournaments.GetLatestTournament(cancellationToken) is { } tournament
            ? new AddPlayersCommand(tournament.Id)
            : null;   // nothing to do this run
}

services.AddQuartz(quartz => quartz.AddIntervalJob<AddPlayersJob>(TimeSpan.FromMinutes(1)));
```

### Job heartbeats and liveness

```csharp
services.AddQuartz(quartz => quartz.AddJobHeartbeats());
services.AddHealthChecks().AddQuartzJobs();   // tagged HealthTags.Live (Abstractions) unless given tags
```

`AddJobHeartbeats()` stamps a heartbeat (`JobHeartbeatRegistry`) whenever any job fires or finishes: one listener, no
code in the jobs. `AddQuartzJobs(maxSilence?, name = "quartz-jobs", failureStatus = Unhealthy, tags?)` fails when a
scheduled job hasn't fired or finished for longer than `maxSilence(interval)` (by default three intervals plus two
minutes: a 1-minute job 5 minutes, a 15-minute job 47). A job's interval is read from its triggers (simple and cron
alike); a paused, finished or one-off trigger isn't checked, and a job not due yet isn't stalled. A job that fires
and fails keeps beating, so an upstream outage doesn't restart the pod. It is meant for `/health/live`: a scheduler
that stopped firing (Shard's rank updates froze for ~29 h) is fixed by a restart. A run counts as silence until it
ends, so give long-running jobs room (`maxSilence: interval => interval * 3 + TimeSpan.FromMinutes(30)`). Time is the
registered `TimeProvider`. Without `AddJobHeartbeats()` the host fails to start, with a message saying so (a container
used without a host gets a check that reports it).

**Which jobs it watches.** Every scheduled job but the outbox's (`OutboxJobs.IsOutboxJob`: the processing and cleanup
jobs of every context). An outbox stalls on its broker or its database, which a restart doesn't fix: watched on
`/health/live`, a broker outage would restart every replica, over and over. The outbox has its own signal for a stall,
`AddOutbox<TDbContext>` (the oldest waiting message's age, Degraded on `/health/ready`) and the `outbox.messages.*`
gauges, and a scheduler that stopped firing is still caught by every other job. Leave other jobs out, or watch the
outbox's after all, with the options overload:

```csharp
services.AddHealthChecks().AddQuartzJobs(
    jobs => jobs
        .Exclude<ImportArchiveJob>()                       // by type (the key AddIntervalJob / AddCronJob give it)
        .Exclude(new JobKey("nightly-report"))             // by key
        .Exclude(job => job.Group == "reports"));          // by predicate

// A service whose only jobs are the outbox's, and would rather restart than alert:
services.AddHealthChecks().AddQuartzJobs(jobs => jobs.WatchOutboxJobs = true);
```

`jobs.MaxSilence` sets the window, as `maxSilence` does. Exclude a job rather than give it an endless window
(`TimeSpan.MaxValue`).

### Monitoring the outbox

Add the meter and the health check; the dashboard and alerts are in `Resrcify.Kubernetes/prod/messagebus-*.yaml`:

```csharp
builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(OutboxDiagnostics.MeterName));
builder.Services.AddHealthChecks().AddOutbox<ShardDbContext>();   // tagged HealthTags.Ready unless given tags
```

| Metric | Type | Tags | What |
|---|---|---|---|
| `outbox.messages.handled` | counter | `context`, `event`, `outcome` | Messages handled: `processed`, `retrying` (failed, tried again later), `gave_up` (failed its last try; left as poison). |
| `outbox.message.duration` | histogram (s) | `context`, `event`, `outcome` | How long handling a message took. |
| `outbox.message.wait` | histogram (s) | `context`, `event` | How long a processed message waited in the outbox. |
| `outbox.messages.waiting` | gauge | `context` | Messages waiting to be processed. |
| `outbox.messages.poison` | gauge | `context` | Messages that gave up. |
| `outbox.oldest_waiting.age` | gauge (s) | `context` | How long the oldest waiting message has waited. |

The two histograms are bucketed by `DurationBuckets.Seconds` (Abstractions: 5 ms to 1 h).

The gauges come from a backlog monitor that measures every 30 s (`BacklogCheckInterval`), so neither a
scrape nor a health check queries the database. Both outbox registrations run it: `AddOutboxProcessing<TDbContext>`
and the bare `quartz.AddProcessOutboxMessagesJob<TDbContext>()` (every 30 s; `AddOutboxProcessing` sets its own
interval). Registering `AddOutbox<TDbContext>` with neither fails the host's start, with a message naming the missing
call (a container used without a host gets a check that reports it instead). `AddOutbox<TDbContext>` fails (degraded by default) when the oldest
waiting message has waited longer than 5 minutes (`maxWaitingAge`; keep it above the processing interval) or when the
backlog can't be measured. Messages that gave up don't fail it; the `OutboxMessagesGaveUp` alert covers them.

### Time

Every timestamp and delay the outbox reads (`OccurredOnUtc`, `ProcessedOnUtc`, `CreatedOnUtc`, `DeletedOnUtc`, the
cleanup cutoff, the lanes' retry delays and polling, the jobs' first runs) comes from the `TimeProvider` registered in
DI, and only from it. Every registration (`AddOutboxProcessing`, `AddProcessOutboxMessagesJob`, `AddOutboxLanes`, the
interval and cron jobs, the heartbeats, the interceptors, the migrations) registers the system clock with
`TryAddSingleton`, so a service needs no registration of its own, and one registered before or after them wins: a
`FakeTimeProvider` added in `ConfigureTestServices` drives the jobs' schedule too. The interceptors take the clock as a
required constructor argument: let the container build them (`AddEntityInterceptors` / `AddOutboxInterceptor`, see
[Interceptors from the container](#interceptors-from-the-container)), or hand one made with `new` the container's. In
tests, register a `FakeTimeProvider` (Microsoft.Extensions.TimeProvider.Testing), then move time with `Advance`:

```csharp
var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero));
services.AddSingleton<TimeProvider>(clock);   // before or after the SharedKernel registrations
services.AddEntityInterceptors().AddOutboxInterceptor();
services.AddDbContext<AppDbContext>((provider, o) => o.AddSaveChangesInterceptors(provider));

clock.Advance(TimeSpan.FromDays(8));   // e.g. past the 7-day cleanup
```

## Related modules

- `Resrcify.SharedKernel.Mediator` includes `UnitOfWorkPipelineBehavior<,>` and `TransactionPipelineBehavior<,>` built on this module.
- `Resrcify.SharedKernel.DomainDrivenDesign` provides domain event abstractions consumed by outbox processing.