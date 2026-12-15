# Host-neutral Durable Task testing

The `UnitTestEx.DurableTask` preview package adds in-memory Durable Task testing to all `TesterBase<TSelf>` application testers, including `GenericTester`, `ApiTester`, `WithGenericTester<TEntryPoint>` and `WithApiTester<Program>`. It has no `Microsoft.Azure.Functions.*` dependency. For Functions methods, add the thin [`UnitTestEx.Azure.Functions.Durable` facade](./azure-durable-functions.md), also preview.

Both Durable packages remain non-exhaustive previews, versioned as the regular UnitTestEx version with a `-preview` suffix; use matching versions of the other UnitTestEx packages. Libraries target **net8.0/net9.0/net10.0/net11.0**. Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` is pinned **exactly**; Abstractions, Worker and Client have a **minimum** version (see the package dependencies), so applications can use newer SDK releases; the minimum lifts the host's older, binary-incompatible transitive SDK selection. If a newer SDK changes the registration shape that UnitTestEx adapts for injected orchestrators, the orchestration fails with an explicit incompatibility error rather than an obscure construction failure.

## Register and run SDK task classes

Use the tester's normal application configuration and service replacements. A standalone `Microsoft.DurableTask.Worker.AzureManaged` application does not need a running DTS worker in these tests; see [the application's own worker](#the-applications-own-worker) when its host registers one.

```csharp
using UnitTestEx;
using UnitTestEx.Azure.Functions.Durable.TestHost;

using var tester = GenericTester.Create<EntryPoint>();
await using var run = await tester.DurableTask()
    .WithSelfDiscovery<WorkflowOrchestrator>()
    .Orchestrator<Request, Result>("Workflow")
    .Activity<string, string>("RemoteWork", (_, input) => $"mock:{input}")
    .StartAsync(request);

await run.WaitForCompletionAsync(assert: result => result.AssertCompleted());
run.Verify();
```

The names/types above are placeholders for the application. The [compiled examples](../tests/UnitTestEx.DurableTask.Test) include real class orchestrations, activities, scoped dependencies, captured logs, mocks, failure metadata, events and timeouts. `ApiDurableTaskTest` and `GenericDurableTaskFixtureTest` exercise both fixture entry points; `DurableTaskWorkerApiTest` shows a shared host with its own worker removed.

`DurableTask()` creates the fluent SDK-host builder. It is an extension on the application tester, not a fixture or a host-lifetime wrapper. The shared public types/extensions retain the original `UnitTestEx.Azure.Functions.Durable.TestHost` namespace, and `VirtualTimeOrchestrationContext` retains `UnitTestEx.Azure.Functions.Durable`, to preserve existing source and binary references. These namespace names do **not** require Functions packages.

### Discovery and explicit overrides

`WithSelfDiscovery()` scans only the tester's application assembly. `WithSelfDiscovery<TMarker>()` adds only the selected marker assembly, without scanning referenced assemblies. Repeating a scan is idempotent.

Discovery accepts concrete closed `ITaskOrchestrator` / `ITaskActivity` implementations, including `TaskOrchestrator<TIn,TOut>` and `TaskActivity<TIn,TOut>` subclasses. Names come from `[DurableTask("Name")]`, otherwise the type name, matching SDK class registration. Abstract/open generic task classes, ambiguous activity/orchestration types, and duplicate names within each kind fail during discovery with the offending identities. An abstract task base in a scanned assembly is therefore an error, not a silently ignored registration.

Explicit roots, children, activities or registry callbacks override discoveries by name. Discovered handlers have no implicit invocation-count expectations; use explicit activity handlers and `.Times(...)` when verification is required. Real discovered activities can have external side effects.

Reuse a host's registration method without rewriting its registry:

```csharp
await using var session = await tester.DurableTask()
    .ConfigureRegistry(Application.RegisterTasks) // Action<DurableTaskRegistry>
    .ConfigureHostServices(services => services.AddSingleton(hostOnlyService))
    .StartHostAsync();
```

The pinned SDK's default orchestrator factories require parameterless construction. UnitTestEx adapts their validated SDK-owned type registrations to application DI; custom factories are left intact. This compatibility adapter is specific to the pinned SDK, not a promise of compatibility with arbitrary future SDK factories.

`.ConfigureRegistryFromHost(workerName?)` instead replays the host's own `AddDurableTaskWorker(...).AddTasks(...)` registrations (the default worker unless named), using the host's public options configuration. They are explicit registrations, so they override discoveries. It is opt-in, never an implicit default, and fails if the host has no registry configuration for that worker.

## The application's own worker

A host that calls `AddDurableTaskWorker(...)` (for example with `.UseDurableTaskScheduler(...)`) registers the worker as a hosted service. Hosts that start (for example `ApiTester`) would then run the real worker against its real backend alongside the in-memory host. Remove it explicitly, once, before the host is built:

```csharp
public class OrderTest : WithApiTester<Program>
{
    protected override void OnConfiguration() => Test.UseDurableTask();

    [Test]
    public async Task Process()
    {
        await using var run = await Test.DurableTask().ConfigureRegistryFromHost()
            .Orchestrator<OrderRequest, string?>("OrderProcessOrchestrator")
            .StartAsync(request);
        (await run.WaitForCompletionAsync()).AssertCompleted();
    }
}
```

- `UseDurableTask()` removes only the hosted service(s) registered by `AddDurableTaskWorker` (all worker names), matched exactly against the pinned SDK's registration. Every other `IHostedService` (outbox relays, subscribers, etc.) still runs; a blanket `RemoveAll<IHostedService>()` is unnecessary.
- It is tester configuration, applied when the host is built and after all other service configurations (so a worker registered by a later `ConfigureServices(...)` call is also removed), and never resets or rebuilds a host. Repeated calls are no-ops; a conflicting repeat throws. Calling it after the host was built without it throws, because the real worker has already started; move it earlier (for example the fixture's `OnConfiguration` or one-time set-up), or explicitly `ResetHost()` first.
- `DurableTask()` and every run/session start (and `StartDurableTaskTestHostAsync(...)`) throw with this guidance when the host's final service registrations contain a worker hosted service without `UseDurableTask()`. Hosts without a worker hosted service (including options-only configuration, or a worker the application already removed) need nothing. `UseDurableTask(removeWorkers: false)` deliberately keeps the worker(s) and permits testing; nothing bypasses the check silently.
- The same rule applies to `FunctionTester`. The Functions Durable extension registers no application worker, so existing Functions tests are unaffected; only an application that adds its own worker must call `UseDurableTask()`.

The host's registered `DurableTaskClient` is **not** rerouted: it still targets the real backend if application code uses it. The in-memory backend is per run/session, so a single host-wide client cannot unambiguously target it. Pass `session.Client` explicitly to the code under test, or replace the application's client-using adapter, as described in [events and sessions](#events-status-and-timer-races).

### Isolation in shared fixtures

Each `StartAsync()` run and each `StartHostAsync()` session owns its own in-memory backend, disposed with it; the backend is never shared through the tester. Tests sharing one tester (and host) may therefore reuse instance IDs and run in parallel without seeing each other's instances, and no host reset is involved. Shared application state (databases, singletons) remains shared, as for any shared fixture.

Captured logging is the exception: as for all non-HTTP UnitTestEx testers, log messages are buffered per tester and drained by whichever run writes its result next. Runs executing concurrently on one shared tester (parallel tests, or a run still executing when the next test starts) can therefore show each other's log messages. Instances and results stay isolated; for attributable logs, avoid overlapping runs on the same tester.

## DI, logging and lifetime

Real tasks resolve services from **the tester's application provider**, including its configured replacements. Each activity invocation/retry owns a fresh async application scope. Each orchestration instance retains its application scope across replay/continuation until the owning run/session is disposed, while a fresh orchestrator object is created per execution episode, as by the SDK worker (a scoped DI registration naturally returns the same object from the retained scope); do not keep state in orchestrator fields. Different instance IDs get separate scopes. Task objects the SDK creates from a registered type are disposed explicitly; DI-owned objects and objects returned by your own factory delegates (directly or via a resolved holder) remain owned by their provider/caller.

Caller-created task instances supplied to typed fluent overloads remain caller-owned.

`ConfigureHostServices(...)` and `StartDurableTaskTestHostAsync(configure, configureServices)` configure the **separate SDK host**. Those registrations do not replace application services; however, explicitly registered activities (`ConfigureRegistry`/`AddActivity<T>()`) resolve dependencies the application does not provide (including an `IEnumerable<T>` the application leaves empty) from the SDK host's invocation services, as they would without UnitTestEx. Entities are passed to the SDK host unchanged and resolve from its services. The SDK host's captured logging uses the tester's `ILoggerFactory`. Orchestration code should use `context.CreateReplaySafeLogger(...)`; injection does not make arbitrary I/O or logging deterministic.

`DurableTaskTestHostFactory.StartAsync(...)` validates the registry callback against a scratch registry before starting the upstream host, so keep that callback registration-only. The SDK invokes `DurableTaskTestHostOptions.ConfigureServices` on its actual worker service collection, with no dry run. The pinned SDK binds its listener before configuring and starting its worker; if either step throws, it does not return a host handle for cleanup.

Dispose runs before the tester. A directly started SDK host owns its adapted scopes and must also be disposed before the tester. Once task cleanup begins, new discovered and registry-backed activity invocations are rejected; an invocation already admitted still releases its own scope. Replaced orchestrator objects created by the tester are retained until teardown only if they need disposal.

All UnitTestEx-started hosts bind an OS-assigned free port. When using Microsoft's `DurableTaskTestHost` directly, start it with `DurableTaskTestHostFactory.StartAsync(configure, options)` instead of `DurableTaskTestHost.StartAsync(...)`: without an explicit port the upstream host binds a random, unchecked port that intermittently fails with "address already in use" when many hosts start in parallel. An explicit `options.Port` is used as-is.

## Events, status and timer races

For a root started by `.StartAsync`, the run exposes:

```csharp
await run.WaitForCustomStatusAsync(metadata => metadata.ReadCustomStatusAs<string>() == "Waiting");
await run.WaitForStateAsync(OrchestrationRuntimeStatus.Running);
await run.RaiseEventAsync("Approval", approval);
await run.WaitForCompletionAsync(assert: result => result.AssertCompleted());
```

All waits default to five seconds and accept a positive timeout. Status waits poll the SDK metadata; a custom-status predicate receives `OrchestrationMetadata`, including typed `ReadCustomStatusAs<T>()`. A wait timeout is not an orchestration failure.

A session exposes `Client`, `Observe<TOutput>(instanceId)`, `RaiseEventAsync(instanceId, name, payload)`, `WaitForCustomStatusAsync(instanceId, predicate)` and `WaitForStateAsync(instanceId, state)`. A run created by `Observe` borrows the session and does not dispose its host. Dispose observers before the session.

For `WaitForExternalEvent` plus durable-timer `WhenAny` flows, supply short timer timeouts through orchestration input. Test the event path after observing the waiting status, and the timeout path without raising the event. **Timers and retry delays use wall-clock time**, not a virtual engine clock. Same-deadline arbitration is not a proven parity guarantee.

## Fidelity boundaries

| Model | What it establishes | What it does not establish |
|---|---|---|
| In-memory Durable Task SDK host | SDK scheduling, serialization, replay, activities/children, event/timer flows and failure metadata | DTS/AzureManaged transport, Functions runtime/indexing/bindings, production serializer or backend parity, deployed authentication/scale/reliability |
| `VirtualTimeOrchestrationContext` | Narrow method-level timer/event branch logic with instant advancement | SDK engine clock, history/replay, activities or children |
| Real-worker/backend integration | Behavior of the selected worker, serializer, transport and backend | Universal parity across other backends or deployed environments |

Buffered-event preservation across `ContinueAsNew` is unsupported by the pinned SDK host; preservation requests warn. Do not emulate parity by reinjecting events. Versioned registrations (`TaskVersion`) are preserved when application registry callbacks are adapted, but the pinned SDK host does not propagate a start version to dispatch, so versioned routing needs real-worker integration. See the [Functions support matrix and real-worker example](./azure-durable-functions.md#support-matrix) for existing coverage; DTS serializer/backend parity needs its own real-worker integration.

[Back to README](../README.md) | [Functions facade](./azure-durable-functions.md) | [AI assistance](./ai-support.md)
