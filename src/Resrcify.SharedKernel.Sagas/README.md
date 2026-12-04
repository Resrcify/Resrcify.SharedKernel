# Resrcify.SharedKernel.Sagas

Long-running processes (sagas) on the SharedKernel message bus: Rebus' saga pipeline, with each saga written as a
declared state machine and stored in the service's own DbContext, next to its outbox.

## What a saga gets

| Feature | How |
|---|---|
| A declared state machine | `Initially(...)` / `During(state, ...)` with `When<TMessage>()`, each message either handled (`Then`, `TransitionTo`, `Finish`) or `Ignore`d in a state. A message a state doesn't name is ignored and counted (`saga.messages.handled`, outcome `unexpected`). `Validate()` finds unreachable states and dead ends (a start without a state, a message named twice in a state, a start nothing correlates); `ToMermaid()` draws it. |
| One transaction | The saga's data, the work its handlers do in the DbContext, its sends, timeouts and requests are saved in one `SaveChanges`, on the message's own DI scope (the one Rebus resolved the handler in). |
| Sends through the outbox | `Send` / `SendLocal` / `Publish` write an outbox message (`SagaMessagesDue`, one per handled message), sent once the transaction committed. From outside a saga (a command handler), `ISagaSender.SendLocal` does the same in the caller's save: a saga starts only if what started it was stored. |
| Named timeouts | `Schedule<TTimeout>(at)` writes an outbox message due at `at` (`OutboxMessage.NextAttemptOnUtc`); scheduling it again replaces it, `Unschedule<TTimeout>()` cancels it. A timeout carries a ticket: one cancelled or replaced after it was sent is ignored. No timeout manager, no RabbitMQ plugin. A timeout that went out and was never taken (its delivery failed every try, e.g. while the database was down, and went to the error queue) is sent again by the monitor once `RedeliverTimeoutsAfter` (2 minutes) past its due time, every `MonitorInterval` until the saga takes it, with a Warning: a saga driven by its own timeouts never stops on a lost one. |
| Requests with a deadline | `Request(kind, itemKey, message, deadline)`: sent through the outbox with the scatter headers (`resrcify-scatter-batch-id` = the saga's id, `-item-key`, `-kind`), which every SharedKernel responder copies onto its reply, and a row in `SagaRequests` until answered. The `ISagaReplyHandler<TResponse>` registered for it (`AddReplyHandler<TResponse, THandler>(kind)`) takes the reply, or the responder's `ScatterRequestFailed` for that kind, outside the saga: thousands of replies never contend for the saga's row. `TakeExpiredAsync` hands the saga the requests whose deadline passed. |
| An in-flight cap | `CountInFlightAsync(kind)` / `FreeSlotsAsync(kind, cap)`: what the saga may still send. |
| A transition log | One `SagaTransitions` row per state change: from, to, the message, when. |
| Observability | Meter and activity source `Resrcify.SharedKernel.Sagas`: messages handled (by saga, message, outcome) and their duration, transitions, requests sent / answered / expired, sagas per state and stuck sagas. A health check (`AddSagas<TDbContext>()`) reports Degraded when a saga that isn't finished has handled nothing for `StuckAfter`. |
| Retention | Finished sagas are deleted with their transitions, correlations and requests after `RetainFinishedFor` (30 days). |
| Administration | `ISagaAdministration` (Abstractions; registered by `AddSagas`), mapped by Web's `app.MapSagaAdministration()` under `/admin/sagas` (authenticated; add the service's policy to the returned group): `ListAsync(SagaFilter)` (by saga, state, idle for at least, finished too; the longest idle first), `GetAsync(id)` (its data as stored, scheduled timeouts, what it waits for by kind, its last 100 transitions), `StopAsync(id, reason)` (it finishes where it is, its unsent timeouts held back, a `Stopped: <reason>` transition; a message it handles meanwhile doesn't save, then finds it finished) and `ResumeAsync(id, reason)` (a stopped saga goes on where it stopped, its timeouts sent at their time, `Resumed: <reason>`; refused for one that finished by itself, whose state is no longer known, or whose timeouts the outbox cleaned up, 7 days by default). Both publish `SagaStopped` / `SagaResumed` before saving, so the service records them (and raises its domain events) in the same transaction. A stop reads the stored JSON, so a saga whose state no longer reads can be stopped too. A stopped saga keeps its correlations until retention: a later start for the same value finds it and is ignored (resume it instead). |
| A test harness | `SagaTestHarness<TSaga, TData, TState>` runs a saga without a bus or a database, on a fake clock: send it messages, advance the clock (due timeouts are delivered), read its state, sends, timeouts and requests. |

## Wiring

```csharp
// Persistence: the saga tables in the service's own DbContext and migration.
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.ApplyOutboxMessageConfiguration();
    modelBuilder.ApplySagaConfiguration();
}

// Infrastructure: the sagas on the bus, stored in that DbContext.
services.AddMessageBus(bus => bus
    .UseRabbitMqFromConfiguration()
    .WithInputQueue("tournamentmanagement")          // replies and timeouts come back here
    .AddRequest<LeaderboardRequest, LeaderboardResponse>()
    .AddSagas<TournamentDbContext>(sagas => sagas
        .AddSaga<EventSyncSaga, EventSync, EventSyncState>()
        .AddReplyHandler<LeaderboardResponse, RosterReplyHandler>("roster")));
services.AddHealthChecks().AddSagas<TournamentDbContext>();
```

**In an app hosting modules** (5.1.0, the Web package's `AddModules`): a saga no listed module owns is not registered
(a module the app doesn't list handles nothing), and the sagas of a module with its own database
(UnitOfWork.Postgres' `AddModuleDatabase`) are stored in it: `AddSagas<ThatModulesDbContext>`, whose saga tables are
then in the module's schema; another context throws at registration. `AddSagas` is still called once per bus, so one
module's database holds the app's sagas.

## Writing a saga

```csharp
public sealed class EventSyncSaga(IBracketWorkRepository brackets)
    : StateMachineSaga<EventSync, EventSyncState>
{
    protected override void Define(SagaDefinition<EventSync, EventSyncState> saga)
    {
        saga.CreateWith<StartEventSync>(message => EventSync.Create(message.EventId, message.Start, message.End));
        saga.Correlate<StartEventSync>(message => message.EventId, sync => sync.Id);

        saga.Initially(
            saga.When<StartEventSync>()
                .Then((context, message) => context.Schedule(new EventStarts(), message.Start))
                .TransitionTo(EventSyncState.Scheduled));

        saga.During(EventSyncState.Scheduled,
            saga.When<EventStarts>().TransitionTo(EventSyncState.Joining));

        saga.During(EventSyncState.Closed,
            saga.When<Pump>().Ignore());
    }
}
```

A handler (`Then`) gets a `SagaContext<TData, TState>`: the data, the saga's id, state and when it entered it, the
clock, and the sends, timeouts and requests. It may change anything in the DbContext; it must not save (the saga's
save commits it all). Saga data is a table of the service's: map it with a `SagaDataConfiguration<TData, TState>`
(its table name and own columns, owned collections; the row's key is the saga's id, a shadow `SagaId`), and change it
with the service's migrations. Per-item work belongs in the service's own tables.

```csharp
internal sealed class EventSyncConfiguration : SagaDataConfiguration<EventSync, EventSyncState>
{
    protected override void ConfigureData(EntityTypeBuilder<EventSync> data)
    {
        data.ToTable("EventSyncs");
        data.HasIndex(sync => sync.Id).IsUnique();   // the aggregate's own id, beside the saga's key
    }
}
```

### With DDD or without

The same saga runs either way; the data says which. Neither kind sees Rebus: the saga runtime keeps the saga's
bookkeeping (its id, revision, timeouts, when it entered its state) in an envelope of its own around the data.

| | Without DDD: `SagaData<TState>` (Sagas package) | With DDD: `AggregateSagaData<TState>` (DomainDrivenDesign package) |
|---|---|---|
| Where it lives | Application, beside the saga | The domain: an aggregate (`AggregateRoot<Guid>`), its own id, a private constructor and a factory |
| Created | With its public parameterless constructor; the starting message's correlation values set | By the saga's factory: `saga.CreateWith<TMessage>(message => Sync.Create(...))` |
| The process's business state | Properties, set by the saga's handlers | Properties with private setters, changed by its methods (its rules) |
| Its state | `State`, set by the saga runtime | `State` (private setter), set by the saga runtime only (`TransitionTo`) |
| Telling other services | `context.Publish(integrationEvent)`, through the outbox | Domain events (`RaiseDomainEvent`), stored by the outbox in the saga's save; the service's domain event handlers publish its integration events |
| A stop and a resume | `SagaStopped` / `SagaResumed` notifications, in the stop's save | Also `OnStopped` / `OnResumed` on the aggregate (as stored, its state what it was doing), saved with the stop |
| Fast tests | `SagaTestHarness`: `Sent`, `SentOf<T>()` | Also `DomainEvents`, `DomainEventsOf<T>()`: what the aggregate raised in the messages saved |

```csharp
// Domain/Features/EventSyncs/EventSync.cs
public sealed class EventSync : AggregateSagaData<EventSyncState>
{
    private EventSync(Guid id, DateTime start, DateTime end) : base(id) { Start = start; End = end; }

    public DateTime Start { get; private set; }
    public DateTime End { get; private set; }
    public string? ProgressPublished { get; private set; }

    public static EventSync Create(Guid eventId, DateTime start, DateTime end) => new(eventId, start, end);

    public void ProgressChecked(string counts, DateTime utcNow)
    {
        if (counts == ProgressPublished)
            return;
        ProgressPublished = counts;
        RaiseDomainEvent(new EventSyncProgressedDomainEvent(Guid.NewGuid(), Id, State, utcNow));
    }

    protected override void OnStopped(string reason, DateTime utcNow)
        => RaiseDomainEvent(new EventSyncStoppedDomainEvent(Guid.NewGuid(), Id, State, reason, utcNow));
}
```

The aggregate's id is its own (an event's id here), not the saga's: correlate a message to it (`sync => sync.Id`),
and the data row keeps the saga's id as its key. Its state is the saga's: one state, set by `TransitionTo`; a method
that reports a move takes the state it moves to (the saga transitions after its handlers). An aggregate with a life of
its own (one other use cases change too) stays an aggregate the saga refers to by id: its steps load it through its
repository.

## Design notes

- Rebus' own saga pipeline (`LoadSagaDataStep`): correlation, creating a saga for an initiating message, the optimistic
  concurrency check (the `Revision` column; a conflict is Rebus' `ConcurrencyException`, retried as a failed message
  and logged by Rebus at Warning).
- One message at a time per saga (`SagaInstanceLocks`): the storage takes the saga's lock before it reads the saga
  (its correlation value's too, for a message found by one), and the message keeps it until its handling ends. A
  saga's messages arriving together (a timeout, a pump, a start sent twice) wait for each other instead of meeting on
  the revision, so a conflict means something unexpected: a second replica handling the same saga, or a write to the
  saga's row outside its messages. The lock is in-process; it's not a distributed lock.
  Each message type of a state machine gets a generated Rebus handler (`Saga<TData>`), so a saga class implements no
  `IHandleMessages<T>`.
- The storage (`EfSagaStorage<TDbContext>`) uses the message's DI scope (Rebus.ServiceProvider keeps it in the incoming
  step context), so the saga and its handler share one DbContext; it saves through `UnitOfWork<TDbContext>` under the
  execution strategy.
- Every message a saga sends itself (timeouts, `SendLocal`) carries `resrcify-saga-id`, and every message type of a
  saga correlates by it too. A save keeps every correlation stored before (a timeout, correlated by the id alone,
  doesn't drop the one a later message is found by) and updates each to the data's value. A saga a message starts gets that message's correlation values from the definition
  (Rebus sets one only when a message has a single correlation).
- **One message at a time per saga** (`SagaInstanceLocks`) is per instance by default. `LockAcrossInstances()` (on
  `AddSagas`) takes the same lock in the database too, as a PostgreSQL session advisory lock on a connection the message
  holds while it is handled (`SagaDatabaseLocks`): two instances' messages of a saga then wait for each other instead of
  meeting on the revision. PostgreSQL only; each message holding a saga's lock holds a connection.
- **Correlations:** a correlation names a property of the data itself (`data => data.OrderId`, not a nested one). The
  storage keeps a row for every property any message correlates by, at its value after each save, so a message finds
  its saga by a property another message set (a payment id set when the order was placed). A property without a value
  yet (null, an empty string, its type's default such as `Guid.Empty` or 0) has no row: sagas that haven't set it don't
  share it. A message's value is read as the property's type (a Guid sent as text, in any case, finds it).
- **A finished saga's messages are ignored** before its state is read, so a finished or stopped saga in a state renamed
  since still loads. A stop or resume tells the data (`OnStopped` / `OnResumed`) only when its stored state reads (else a
  Warning says so); the administration shows and stops a saga whose data row is gone.
- **The data never sees Rebus:** Rebus stores an envelope (`SagaEnvelope<TData, TState>`: the saga's id, revision,
  state entry, finish, timeouts) around the data, and correlates by the data's properties through it
  (`saga => saga.Data.EventId`, stored as `EventId`). The data implements only `ISagaData<TState>` (Abstractions: its
  `State`, set by the runtime through the property's own setter, private or not), so a domain aggregate can be one
  (`AggregateSagaData<TState>`, DomainDrivenDesign, an `IAggregateRoot` whose events the outbox's interceptor stores as
  any aggregate's). The runtime, the storage and the administration are the same for both kinds.
- **Saga data across releases** is the service's migrations, as for any table:
  - **A property** renamed is a `RenameColumn` (EF scaffolds a drop and an add, which loses the values: edit it),
    removed a `DropColumn`, added a column with a default that suits the sagas stored without it. A correlation property
    renamed also moves its `SagaCorrelations` rows (`UPDATE "SagaCorrelations" SET "Property" = …`) in that migration.
  - **A state** renamed or removed while sagas may be in it is a data migration moving them
    (`UPDATE "SagaInstances" SET "State" = '<new>' WHERE "SagaType" = '<saga>' AND "State" = '<old>'`), or those sagas are
    stopped first. A host whose state machine no longer has a state an unfinished saga is stored in **doesn't start**
    (`SagaStoredStatesCheck`, after the migrations), naming the sagas and the state; nor does one whose saga data isn't
    mapped. A deploy stops at its first instance instead of every message of those sagas failing.
  - **A forgotten migration** is caught by EF Core's pending model changes: a test per service
    (`context.Database.HasPendingModelChanges().ShouldBeFalse()`).
  - **A message type** moved to another namespace or assembly still resolves for the sends and timeouts already in the
    outbox (by its class name); a class renamed is a new message, as on the bus.
- `Define` runs once at registration on an instance built without its dependencies (to learn the message types), so it
  must only declare; its actions run on the message's own instance.
- A finished saga keeps its row (state, data, `FinishedOnUtc`) until retention deletes it: a late message finds it and
  is ignored, instead of starting a new saga.
- One `AddSagas` per bus (a second call fails), and a message type belongs to one saga (a second saga naming it fails
  the registration): Rebus runs every handler of a message in one scope before any saga is saved, and a save flushes
  the scope's DbContext. Another handler of a saga's message (a plain `IHandleMessages<T>`) shares that scope, so its
  changes go into the saga's save.
- A request carries its ask's ticket in the item key (`<key>#<ticket>`, which responders copy back unchanged): a
  reply settles only the ask it answers. A reply to an earlier ask of an item asked again is late (`IsLate`) and
  leaves the newer ask waiting; a reply handler should change nothing on a late failure.
- A timeout's outbox message occurs at its due time (its `OccurredOnUtc`): the outbox orders and ages it from then,
  and counts it as `scheduled` until it is due. Its messages are stored by type and assembly name, without the
  version, so a timeout written by one release resolves in another.
- The stuck-saga check counts a saga quiet for `StuckAfter`, whatever it waits for: a saga that waits days on a
  timeout gives itself a heartbeat (a shorter timeout that schedules itself again) to stay off it.
