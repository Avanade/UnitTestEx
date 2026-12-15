# UnitTestEx.Azure.Functions.Durable (preview)

Optional **preview** Functions entry-point and attribute-discovery facade over the **UnitTestEx.DurableTask** preview. Shared SDK-host builders, activity mocks, verification, diagnostics and the separate virtual-time context live in the host-neutral package. Use the matching regular UnitTestEx version (this package adds a `-preview` suffix).

Call `functions.DurableTask()` on the existing FunctionTester to create the builder; it does not create a fixture or own the application host. Discovery combines Functions attributes with SDK task classes. Shared public namespaces are retained, with type forwards from this assembly. If the application registers its own Durable Task worker, call `functions.UseDurableTask()` first ([details](https://github.com/Avanade/UnitTestEx/blob/main/docs/durable-task.md#the-applications-own-worker)). For non-Functions Generic/API hosts, install only the host-neutral package and use its [guide](https://github.com/Avanade/UnitTestEx/blob/main/docs/durable-task.md).

**Preview and scope:** This evolving implementation targets key testing scenarios, not exhaustive Durable Functions coverage. It depends on Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` (pinned exactly); breaking changes may occur between preview releases. [Request additional scenarios](https://github.com/Avanade/UnitTestEx/issues/new/choose).

## Quick start

```csharp
using System;
using System.Threading.Tasks;
using UnitTestEx;
using UnitTestEx.Azure.Functions.Durable.TestHost;

using var functions = FunctionTester.Create<WorkflowActivities>();
await using var run = await functions.DurableTask()
    .Orchestrator<string, string>("OutputProbe", (_, input) => Task.FromResult(input))
    .StartAsync("hello");
await run.WaitForCompletionAsync(TimeSpan.FromSeconds(10),
    result => result.AssertCompleted().AssertOutput("hello"));
```

Use an ordinary class from your Functions application assembly in place of `WorkflowActivities`. This minimal delegate checks wiring; register delegates to real application orchestrations/activities to test their behavior. The [showcase](https://github.com/Avanade/UnitTestEx/blob/main/tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskShowcaseTest.cs) runs a real batch body with controlled activity responses.

To run application activities and orchestrations without forwarding delegates, use `functions.DurableTask().WithSelfDiscovery()`. It scans only the parent marker's assembly; `WithSelfDiscovery<T>()` adds another marker's assembly. Explicit registrations override discoveries. Direct orchestration runs select a root with `.Orchestrator(...)`; for a starter function, use `.StartHostAsync()`, pass `session.Client` explicitly, and observe its known instance ID with `session.Observe<TOutput>(id)`. See the [starter example](https://github.com/Avanade/UnitTestEx/blob/main/docs/azure-durable-functions.md#test-a-starter-function). Dispose the run before the session and FunctionTester. Real instance activities use owned invocation scopes; discovered instance orchestrations retain separate scopes across replay until session/run disposal. Duplicate names/unsupported signatures fail early. Wrappers emitted by the `Microsoft.DurableTask.Generators` source generator (`Microsoft.DurableTask.GeneratedDurableTaskExtensions`) are skipped in favour of their class-based tasks; user-authored duplicate names still fail. Real activities may have external side effects.

## Boundaries

- SDK-host orchestration timers and retry delays use wall-clock time, not virtual time.
- `VirtualTimeOrchestrationContext` is a separate method-level timer/event tool without engine history/replay or activity/child execution.
- The pinned SDK host has a buffered-event preservation limitation across `ContinueAsNew`; use real-worker integration to test preservation.
- SDK-host tests do not run the Functions worker or prove binding/serializer parity. Ordinary activity-method tests use `FunctionTester.Trigger<T>()` without this optional package.
- Starter tests invoke the method directly with an SDK-host client; they do not exercise Service Bus delivery or `[DurableClient]` binding.

## AI assistance and documentation

The package includes `skills/unittestex-durable/SKILL.md`, matching this package's APIs and boundaries. See [discovery and optional installation](https://github.com/Avanade/UnitTestEx/blob/main/docs/ai-support.md).

- [Durable guide and support matrix](https://github.com/Avanade/UnitTestEx/blob/main/docs/azure-durable-functions.md)
- [Architecture](https://github.com/Avanade/UnitTestEx/blob/main/docs/azure-durable-functions-design.md)
- [Real Functions integration](https://github.com/Avanade/UnitTestEx/blob/main/docs/azure-durable-functions.md#real-functions-workerbackend-integration)
