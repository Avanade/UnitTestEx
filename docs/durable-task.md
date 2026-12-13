# Host-neutral Durable Task testing

The `UnitTestEx.DurableTask` preview package adds in-memory Durable Task testing to all `TesterBase<TSelf>` application testers, including `GenericTester`, `ApiTester`, `WithGenericTester<TEntryPoint>` and `WithApiTester<Program>`. It has no `Microsoft.Azure.Functions.*` dependency. For Functions methods, add the thin [`UnitTestEx.Azure.Functions.Durable` facade](./azure-durable-functions.md), also preview.

Both Durable packages remain non-exhaustive previews, versioned as the regular UnitTestEx version with a `-preview` suffix; use matching versions of the other UnitTestEx packages. Libraries target **net8.0/net9.0/net10.0/net11.0**. Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` is pinned **exactly**; Abstractions, Worker and Client are pinned exactly to one aligned version to avoid binary incompatibility.

## Register and run SDK task classes

Use the tester's normal application configuration and service replacements. A standalone `Microsoft.DurableTask.Worker.AzureManaged` application does not need a running DTS worker in these tests.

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

The names/types above are placeholders for the application. The [compiled examples](../tests/UnitTestEx.DurableTask.Test) include real class orchestrations, activities, scoped dependencies, captured logs, mocks, failure metadata, events and timeouts. `ApiDurableTaskTest` and `GenericDurableTaskFixtureTest` exercise both fixture entry points.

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

## DI, logging and lifetime

Real tasks resolve services from **the tester's application provider**, including its configured replacements. Each activity invocation/retry owns a fresh async application scope. Each orchestration instance retains its application scope and task instance across replay/continuation until the owning run/session is disposed. Different instance IDs get separate scopes. SDK-factory-created unregistered task objects are disposed explicitly; DI-owned objects remain provider-owned.

Caller-created task instances supplied to typed fluent overloads remain caller-owned.

`ConfigureHostServices(...)` and `StartDurableTaskTestHostAsync(configure, configureServices)` configure the **separate SDK host**. Those registrations do not replace application services. The SDK host's captured logging uses the tester's `ILoggerFactory`. Orchestration code should use `context.CreateReplaySafeLogger(...)`; injection does not make arbitrary I/O or logging deterministic.

Dispose runs before the tester. A directly started SDK host owns its adapted scopes and must also be disposed before the tester.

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

Buffered-event preservation across `ContinueAsNew` is unsupported by the pinned SDK host; preservation requests warn. Do not emulate parity by reinjecting events. See the [Functions support matrix and real-worker example](./azure-durable-functions.md#support-matrix) for existing coverage; DTS serializer/backend parity needs its own real-worker integration.

[Back to README](../README.md) | [Functions facade](./azure-durable-functions.md) | [AI assistance](./ai-support.md)
