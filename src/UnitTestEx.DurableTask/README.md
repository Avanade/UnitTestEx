# UnitTestEx.DurableTask (preview)

Host-neutral **preview** in-memory Durable Task testing for `GenericTester`, `ApiTester` and their `WithGenericTester<T>` / `WithApiTester<T>` fixtures. Use the matching regular UnitTestEx version (this package adds a `-preview` suffix). No `Microsoft.Azure.Functions.*` dependency is required.

The package pins Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` exactly, and sets a minimum version for Abstractions, Worker and Client (see this package's dependencies) so newer SDK releases can be used. An unsupported SDK registration shape fails explicitly. This is a non-exhaustive preview; upstream or facade APIs can change between preview releases.

## Quick start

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

`EntryPoint` supplies the ordinary GenericTester application configuration. `WorkflowOrchestrator` identifies the assembly containing your real SDK task classes; `Workflow`, `RemoteWork`, `Request`, `Result` and `request` are application-specific. Use your existing API tester instead for ASP.NET Core.

`DurableTask()` creates a builder on the existing tester; it is not a fixture or an application-host owner. Shared public types and extensions deliberately retain the `UnitTestEx.Azure.Functions.Durable.TestHost` namespace (and `UnitTestEx.Azure.Functions.Durable` for `VirtualTimeOrchestrationContext`) for compatibility. The namespace does **not** imply a Functions dependency.

Discovery is opt-in and assembly-local. Concrete closed `ITaskOrchestrator` / `ITaskActivity` classes use `[DurableTask]` names, or their type names when unannotated. Abstract/open generic classes and duplicate names fail early. Explicit registrations override discoveries. `.ConfigureRegistry(Application.RegisterTasks)` reuses an `Action<DurableTaskRegistry>` without discovery; `.ConfigureRegistryFromHost()` replays the host's own `AddDurableTaskWorker(...).AddTasks(...)` registrations.

When the host registers its own worker (for example a Durable Task Scheduler worker), call `Test.UseDurableTask()` once before the host is built (for example in the fixture's `OnConfiguration`). It removes only the `AddDurableTaskWorker` hosted service(s); other hosted services still run, and the host is never reset. `DurableTask()` throws with this guidance if the worker is still registered; `UseDurableTask(removeWorkers: false)` keeps it deliberately. The host's `DurableTaskClient` is not rerouted; pass `session.Client` explicitly. Each run/session owns its in-memory backend, so shared-fixture tests can reuse instance IDs without leakage.

Real activities use a fresh async application scope per invocation. Orchestrators retain an application scope per instance through replay/continuation, released when the run or session is disposed; a fresh orchestrator object is created per execution episode, as by the SDK worker. `.ConfigureHostServices(...)` configures the separate SDK host, not the application provider.

## Drive and assert

`StartHostAsync()` returns a session with `Client` and `Observe<TOutput>(id)`. Runs expose `RaiseEventAsync(name, payload)`, `WaitForCustomStatusAsync(predicate)` and `WaitForStateAsync(state)`; session equivalents accept an instance ID. Waits are bounded and default to five seconds. Activity mocks/scripted responses, invocation verification and managed log/failure diagnostics are shared with the Functions facade.

SDK timers and retries use **wall-clock time**: pass short timeouts through orchestration input for timer/event tests. The separate virtual-time context tests narrow method-level timer/event logic, not SDK history/replay or activities/children.

When using Microsoft's `DurableTaskTestHost` directly, start it with `DurableTaskTestHostFactory.StartAsync(...)`; it binds a free port rather than the upstream host's random, unchecked port, which collides under parallel load.

SDK-host success does not prove DTS, Functions worker, serializer, transport or backend parity. Use real-worker/backend integration for those claims. Buffered-event preservation across `ContinueAsNew` is unsupported by the pinned host.

## Documentation and AI assistance

- [Host-neutral guide](https://github.com/Avanade/UnitTestEx/blob/main/docs/durable-task.md)
- [Compiled Generic/API examples](https://github.com/Avanade/UnitTestEx/tree/main/tests/UnitTestEx.DurableTask.Test)
- [Functions facade](https://github.com/Avanade/UnitTestEx/blob/main/docs/azure-durable-functions.md)
- [Skill discovery](https://github.com/Avanade/UnitTestEx/blob/main/docs/ai-support.md)

The package contains the inert `skills/unittestex-durable/SKILL.md`; restore does not install or activate repository instructions.
