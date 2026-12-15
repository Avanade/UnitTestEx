---
name: unittestex-durable
description: Write host-neutral UnitTestEx Durable Task preview tests from GenericTester or ApiTester, with SDK class discovery, scoped DI, registry callbacks, activity mocks, event/timer coordination and fluent diagnostics. Distinguish SDK replay from real DTS/Functions worker or backend integration.
license: MIT
---

# Durable Task testing (v7.1 preview)

Use the `UnitTestEx.DurableTask` preview package with matching regular UnitTestEx versions (the preview adds a `-preview` suffix). For Functions attribute discovery, use the `UnitTestEx.Azure.Functions.Durable` preview, which references this package. Neither preview is exhaustive.

## Arrange the application's real services

Use `GenericTester.Create<TEntryPoint>()`, `ApiTester.Create<TProgram>()`, or the corresponding `WithGenericTester<T>` / `WithApiTester<T>` fixture. Preserve ordinary tester startup/configuration; apply service replacements before host initialization. Do not require a DTS worker or invent test-only orchestration startup.

If the host registers its own worker (`AddDurableTaskWorker(...)`, e.g. `.UseDurableTaskScheduler(...)`), call `Test.UseDurableTask()` once before the host is built (fixture `OnConfiguration`/one-time set-up). It removes only that worker's hosted service(s), never other hosted services, and never resets the host. Never use `RemoveAll<IHostedService>()`. `DurableTask()` throws if the worker is still registered; `UseDurableTask(removeWorkers: false)` deliberately keeps it. Do not expect the host's `DurableTaskClient` to target the in-memory backend; pass `session.Client` explicitly. Each run/session owns its backend, so shared-fixture tests may reuse instance IDs.

Import `UnitTestEx.Azure.Functions.Durable.TestHost` for shared APIs. This retained compatibility namespace does not introduce a Functions dependency. Call `tester.DurableTask()` to create the builder on the existing tester; it is not a fixture or an application-host owner.

Select one registration path:

- `.WithSelfDiscovery()` scans only the tester's application assembly; `.WithSelfDiscovery<TMarker>()` adds exactly that marker assembly. Concrete closed SDK `ITaskOrchestrator` / `ITaskActivity` implementations use `[DurableTask]` names or type names. Abstract/open generic types and duplicate discovered names fail early.
- `.ConfigureRegistry(Application.RegisterTasks)` reuses the application's `Action<DurableTaskRegistry>`; `.ConfigureRegistryFromHost(workerName?)` replays the host's own `AddTasks(...)` registrations. Explicit entries override discovery. Custom factories remain application-owned registrations; the pinned SDK's default class factories are adapted for tester DI.
- `.Orchestrator<TIn,TOut>(name, delegateOrInstance)` and `.Activity<TIn,TOut>(...)` provide explicit handlers. Caller-created instances/dependencies remain caller-owned.

Select a discovered/registered root with `.Orchestrator<TIn,TOut>(name)` (or `.Orchestrator<TOut>(name)` without input). Use `.StartAsync(input)` then bounded waits/assertions. Real activity invocations own fresh async **application** scopes, including retries. Each orchestration instance retains its scope across replay/continuation until its run/session is disposed, but a fresh orchestrator object is created per execution episode (as by the SDK worker): never keep state in orchestrator fields.

`.ConfigureHostServices(...)` configures the separate in-memory SDK host. It does not replace the tester application's services. Captured logging uses the tester's `ILoggerFactory`; orchestration code still needs replay-safe context logging.

## Control execution

For a directly scheduled workflow, `await using` the run. For an application starter, `await using` a session from `.StartHostAsync()`, pass `session.Client` explicitly, and observe a known ID using `session.Observe<TOut>(id)`. Observers borrow the session and never own its host.

Wait for `run.WaitForCustomStatusAsync(metadata => ...)` or `run.WaitForStateAsync(state)`, then `run.RaiseEventAsync(name, payload)` to drive external events. Session equivalents accept the instance ID. Defaults are five-second bounded waits; timeout does not imply orchestration failure.

Use short **input-supplied** timer delays for `WaitForExternalEvent` / durable-timer `WhenAny` branches. SDK timers and retry delays use wall-clock time; never claim the separate `VirtualTimeOrchestrationContext` advances the SDK host.

If using Microsoft's `DurableTaskTestHost` directly, start it with `DurableTaskTestHostFactory.StartAsync(configure, options)`, never `DurableTaskTestHost.StartAsync(...)` without a port (its random port collides under parallel load).

## Mocks, assertions and boundaries

Use `ActivityMock.ByMatch` for concurrent fan-out; `ActivityMock.InOrder` is handler arrival order, not guaranteed orchestration scheduling order. `ActivityResponse.Match` / `.Next` script responses; `.Pending()` awaits release, `.After(...)` uses real time. Bound invocation/release waits. Mocked activity bodies are not tested.

Arrange managed expectations before completion. After `WaitForCompletionAsync`, assert status/output/failure metadata; `run.Verify()` checks explicit activity counts and `mock.Verify()` checks response consumption. Discovered handlers have no implicit count expectations. Never swallow host or assertion errors.

This is the in-memory SDK engine, not DTS/AzureManaged delivery, Functions indexing/bindings, deployed reliability, or serializer/backend parity. Those require real-worker/backend integration. Buffered-event preservation across `ContinueAsNew` is unsupported. The separate method-level virtual-time context has no history/replay and rejects activities/children.

- [Host-neutral guide](https://github.com/Avanade/UnitTestEx/blob/main/docs/durable-task.md)
- [Compiled Generic/API examples](https://github.com/Avanade/UnitTestEx/tree/main/tests/UnitTestEx.DurableTask.Test)
- [Functions discovery and support matrix](https://github.com/Avanade/UnitTestEx/blob/main/docs/azure-durable-functions.md)
