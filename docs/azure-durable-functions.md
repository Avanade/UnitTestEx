# Azure Durable Functions testing

**Preview disclaimer:** This package is intentionally marked as preview because it depends on Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` package. Neither the dependency nor this integration should be treated as a stable API contract: **breaking changes may occur at any time**, including between preview releases.

**Scope and evolution:** This implementation targets key Durable Functions testing scenarios; it is not exhaustive and does not cover every Durable Functions feature or behavior. The API and coverage are intended to evolve with practical usage and community feedback. Feature requests and suggestions are welcome: [submit a request](https://github.com/Avanade/UnitTestEx/issues/new/choose) describing your scenario and the testing capability you need. See the [support matrix](#support-matrix) for supported scenarios and known limitations.

The optional **`UnitTestEx.Azure.Functions.Durable`** preview package is a thin Functions entry-point and attribute-discovery layer over the **`UnitTestEx.DurableTask`** preview package. The host-neutral package owns the fluent SDK-host facade, activity mocks, assertions, diagnostics and separate method-level virtual-time context. Both Durable packages share the regular UnitTestEx version with a `-preview` suffix; use matching versions of the other UnitTestEx packages. Test-framework integration remains in core.

For standalone Durable Task worker hosts, Generic/API tester fixtures, class discovery, registry callbacks and DI ownership, start with the [host-neutral Durable Task guide](./durable-task.md). Call `DurableTask()` on the existing tester to create the builder; it does not create another fixture or own the application host. The Functions facade combines SDK task-class discovery with existing `[Function]` / `[ActivityTrigger]` / `[OrchestrationTrigger]` method discovery. Shared namespaces remain unchanged and shared types are forwarded to the new assembly. If the Functions application registers its own Durable Task worker (`AddDurableTaskWorker`), call `functions.UseDurableTask()` first; see [the application's own worker](./durable-task.md#the-applications-own-worker). The Functions Durable extension itself registers none.

**Clock limitation:** The SDK host has no supported virtual-clock control; orchestration timers and retry delays use wall-clock time. Our upstream request is tracked in [microsoft/durabletask-dotnet#843](https://github.com/microsoft/durabletask-dotnet/issues/843). The separate method-level virtual-time context does not change the SDK host's clock; see [timers and virtual time](#timers-and-virtual-time).

Add the package to your test project:

```shell
dotnet add package UnitTestEx.Azure.Functions.Durable --prerelease
```

The host API uses the `UnitTestEx.Azure.Functions.Durable.TestHost` namespace; this is not a separate package. `VirtualTimeOrchestrationContext` is in `UnitTestEx.Azure.Functions.Durable`. Libraries target **.NET 8/9/10/11**; the dedicated orchestration/context suite targets **.NET 10/11**.

[Back to README](../README.md) | [Support matrix](#support-matrix) | [Architecture and design](./azure-durable-functions-design.md)

## Choose the right test

| Question | Test path | Boundary |
|---|---|---|
| Does an activity method use its services and return the right value? | Existing `FunctionTester.Trigger<T>()`; see [activity invocation](./azure-functions.md#durable-activity-invocation). | Direct invocation, not Durable scheduling or failure translation. |
| Does the real orchestration coordinate activities, children, events and failures? | Preview `FunctionTester.DurableTask()` in the optional Durable package. | The standalone in-memory Durable Task SDK engine, including its serialization and replay; not the Functions worker. |
| Does timer/event coordination work when advancing a long timeout instantly? | `VirtualTimeOrchestrationContext` in the optional Durable package. | Narrow method-level context, not engine scheduling, history or replay. It rejects activity and child calls. |
| Can Functions discover, bind and run the workflow against a backend? | Separate [Functions/Azurite integration suite](#real-functions-workerbackend-integration). | Real Functions worker and Azure Storage provider with local emulator storage, not deployed Azure services. |

The existing Functions package remains independent of Durable Task. The optional Functions Durable facade references it and the host-neutral Durable package, not the other way around. SDK-host and method-level virtual-time testing share the host-neutral package but remain distinct execution models. The host pins Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` **exactly**; see [dependencies and frameworks](#dependency-and-framework-boundary).

## Showcase: fan-out, controlled completion, fan-in

The runnable [showcase tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskShowcaseTest.cs) execute the real [`BatchOrchestration.ProcessBatch`](../tests/UnitTestEx.DurableFunction/BatchOrchestration.cs). They normalize the reference, fan out item calls, total their results, and call a child orchestration. Item processing is substituted; the examples show both a substituted child and the real discovered child.

### Understand the application being tested

The [input/output records](../tests/UnitTestEx.DurableFunction/WorkflowModels.cs) describe a `BatchRequest` containing a reference and `WorkItem[]`, each with an ID and amount. Each processed `ItemResult` retains the ID and doubles the amount. The resulting `BatchResult` contains the normalized reference, summed processed amounts and ordered results.

| Function/body | Role in the application | What the explicit showcase below executes |
|---|---|---|
| [`BatchOrchestration.ProcessBatch`](../tests/UnitTestEx.DurableFunction/BatchOrchestration.cs) | Static parent orchestration: read input, normalize the reference, fan out item calls, fan in their results, calculate the total, report `Finalizing`, then await a finalization child. | **Real body**, using the SDK host's orchestration context. |
| [`ActivityTransforms.NormalizeReference`](../tests/UnitTestEx.DurableFunction/ActivityTransforms.cs) | Reject blank input, trim whitespace and convert the reference to invariant uppercase. | **Real body**, once: `" batch-7 "` becomes `"BATCH-7"`. |
| [`WorkflowActivities.ProcessItem`](../tests/UnitTestEx.DurableFunction/WorkflowActivities.cs) | Reject negative amounts, log the item ID through `FunctionContext` and asynchronously return the ID with twice the amount. | **Mocked**, three calls: outputs A/20, B/40 and C/60. Its production validation, activity logging and context are not exercised here. |
| [`ActivityTransforms.TotalItems`](../tests/UnitTestEx.DurableFunction/ActivityTransforms.cs) | Sum processed `ItemResult.Amount` values, not original input amounts. | **Real body**, once: 20 + 40 + 60 = 120. |
| [`BatchOrchestration.FinalizeBatch`](../tests/UnitTestEx.DurableFunction/BatchOrchestration.cs) | Instance child orchestration: call `RecordWorkflow`, then `PublishWorkflow`, then return the aggregate unchanged. | **Substituted child delegate**, which immediately returns its input. The parent still makes a real SDK sub-orchestration call, but this production child body is not executed. |
| [`WorkflowActivities.RecordWorkflow`](../tests/UnitTestEx.DurableFunction/WorkflowActivities.cs) | Send the normalized reference to the injected `IWorkflowJournal`. | **Not invoked**, because finalization is substituted. |
| [`WorkflowActivities.PublishWorkflow`](../tests/UnitTestEx.DurableFunction/WorkflowActivities.cs) | Send the completed aggregate to the injected journal and await publication. | **Not invoked**. The [sample journal](../tests/UnitTestEx.DurableFunction/WorkflowJournal.cs) only logs; it is not a storage or broker integration. |

`ProcessBatch` materializes all three activity calls before awaiting `Task.WhenAll`, allowing concurrent execution. `Task.WhenAll` returns results in the original task-list order: the test finishes handlers C/B/A, but expects A/B/C in the aggregate. Each item call has a maximum of **three attempts** with a **one-second initial retry interval**; this showcase supplies successful responses and does not exercise retry failure/recovery.

Before scheduling the child, the parent writes a `Finalizing` custom status with the durable context's UTC time and emits a replay-safe log message. It derives the child instance ID from `context.NewGuid()`, not a nondeterministic `Guid.NewGuid()`. Its final return value comes from the child; the showcase's pass-through child makes that the aggregate unchanged.

`FunctionTester.Create<WorkflowActivities>()` uses that type to find the application's normal [entry point](../tests/UnitTestEx.DurableFunction/Program.cs), which registers `IWorkflowJournal`. It does not automatically invoke or register all of the class's activities. The builder below explicitly chooses each real or substitute delegate. Real `ProcessItem` validation/context/logging and journal behavior have separate [direct activity tests](../tests/UnitTestEx.NUnit.Test/DurableActivityTest.cs); the full SDK-host workflow is exercised in [`DurableTaskHostTest`](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskHostTest.cs).

### Arrange and run the showcase

The types below come from the [sample application](../tests/UnitTestEx.DurableFunction). Imports are `UnitTestEx`, `UnitTestEx.Azure.Functions`, `UnitTestEx.Azure.Functions.Durable.TestHost`, `UnitTestEx.DurableFunction`, `Moq`, and `NUnit.Framework`; log expectations additionally use `UnitTestEx.Expectations`.

```csharp
// Match by input rather than nondeterministic concurrent dispatch order.
using var processItems = ActivityMock.ByMatch(
[
    ActivityResponse.Match<WorkItem, ItemResult>(item => item.Id == "A", item => new ItemResult(item.Id, item.Amount * 2m)).Pending(),
    ActivityResponse.Match<WorkItem, ItemResult>(item => item.Id == "B", item => new ItemResult(item.Id, item.Amount * 2m)).Pending(),
    ActivityResponse.Match<WorkItem, ItemResult>(item => item.Id == "C", item => new ItemResult(item.Id, item.Amount * 2m)).After(TimeSpan.FromMilliseconds(100))
]);

// Normal application startup; no custom Program class or running Functions worker.
using var functions = FunctionTester.Create<WorkflowActivities>();
var request = new BatchRequest(" batch-7 ", [new("A", 10m), new("B", 20m), new("C", 30m)]);

await using var test = await functions.DurableTask()
    .Orchestrator<BatchRequest, BatchResult>(nameof(BatchOrchestration.ProcessBatch), (context, _) => BatchOrchestration.ProcessBatch(context))
    .Activity<string, string>(nameof(ActivityTransforms.NormalizeReference), (_, reference) => ActivityTransforms.NormalizeReference(reference), configure: options => options.Times(Times.Once()))
    .Activity<WorkItem, ItemResult>(nameof(WorkflowActivities.ProcessItem), processItems.InvokeAsync, configure: options => options.Times(Times.Exactly(3)))
    .Activity<ItemResult[], decimal>(nameof(ActivityTransforms.TotalItems), (_, results) => ActivityTransforms.TotalItems(results), configure: options => options.Times(Times.Once()))
    .SubOrchestrator<BatchResult, BatchResult>(nameof(BatchOrchestration.FinalizeBatch), (_, input) => Task.FromResult(input))
    .StartAsync(request);

// Wait for every plan to be assigned, then finish the handlers in C/B/A order.
await processItems.WaitForAllInvocationsAsync();
await processItems[2].WaitForCompletionAsync(TimeSpan.FromSeconds(5));
await processItems[1].ReleaseAsync(TimeSpan.FromSeconds(5));
await processItems[0].ReleaseAsync(TimeSpan.FromSeconds(5));

// Fan-in retains A/B/C input order, regardless of handler completion order.
var expected = new BatchResult("BATCH-7", 120m, [new("A", 20m), new("B", 40m), new("C", 60m)]);
await test.WaitForCompletionAsync(TimeSpan.FromSeconds(10), result => result.AssertCompleted().AssertOutput(expected));
Assert.That(processItems.CompletionOrder.Select(item => item.Id), Is.EqualTo(new[] { "C", "B", "A" }));
processItems.Verify();
test.Verify();
```

`.After(...)` is a real wall-clock activity delay. It does not advance orchestration time. Response completion signals identify handler completion, not the order in which the engine processes the results. The [original full test](../tests/UnitTestEx.Azure.Functions.Durable.Test/FluentBatchOrchestrationTest.cs) additionally keeps the child pending, observes `Finalizing` while running, and sends an event to the child's instance through the SDK client.

## Arrange activity responses

| API | Meaning |
|---|---|
| `ActivityMock.ByMatch([ActivityResponse.Match<TInput,TOutput>(predicate, factory), ...])` | Each invocation must match exactly one unused plan. Zero or multiple matches fail the activity; there is no ordered fallback. |
| `ActivityMock.InOrder([ActivityResponse.Next<TInput,TOutput>(factory), ...])` | Consume plans by handler arrival, not orchestration source order. Useful for repeated calls/retries; exhaustion fails the activity. |
| No completion modifier | Return the factory's value immediately. A throwing factory fails that activity attempt. |
| `.Pending()` / `mock[index].ReleaseAsync(timeout)` | Hold until explicitly released; releasing also waits for the handler to finish. |
| `.After(duration)` | Return after a real-time delay. Cannot be combined with `.Pending()`. |
| `mock[index]` | Zero-based declaration position in either matching mode, not invocation order. |
| `mock.WaitForAllInvocationsAsync(timeout?)` | Wait for every plan to be assigned, not completed; default five seconds. |
| `mock.Verify()` | Check that every plan was assigned, including failed attempts or responses still pending completion. |

Plans freeze when attached to a mock and cannot be reused, shared or configured twice. Each attempt consumes one plan, including retries. In match mode, overlapping unused predicates are ambiguous even when intended for successive retries; use `InOrder` for repeated identical inputs. `using` disposes a mock and cancels blocked gates, delays and response waiters; it does not stop synchronous output factories already executing.

Register `mock.InvokeAsync` through `.Activity(...)`. `configure: options => options.Times(...)` sets registered activity-count expectations, checked explicitly by `test.Verify()` after completion. Without an override, verification expects at least one call. This is separate from checking individual response-plan consumption. Neither verification runs automatically.

## Events, status and assertions

For the real approval orchestration, an event can win while its unchanged 24-hour timer remains pending:

```csharp
using var functions = FunctionTester.Create<WorkflowActivities>();
await using var test = await functions.DurableTask()
    .Orchestrator<ApprovalRequest, ApprovalDecision>(
        nameof(ApprovalOrchestration.AwaitApproval),
        (context, _) => ApprovalOrchestration.AwaitApproval(context))
    .StartAsync(new ApprovalRequest(TimeSpan.FromHours(24)));

await test.WaitForStartAsync();
await test.RaiseEventAsync("Approved", new ApprovalDecision(true));
await test.WaitForCompletionAsync(assert: result => result.AssertOutput(new ApprovalDecision(true)));
```

See the [approval example](../tests/UnitTestEx.Azure.Functions.Durable.Test/FluentDurableTaskTest.cs). Waiting for start is optional: the pinned SDK host buffers early events. Do not rely on a particular winner when an event and timer share the exact deadline.

`WaitForStartAsync`, `WaitForCompletionAsync` and `WaitForCustomStatusAsync` accept a nullable timeout, default to five seconds, and reject nonpositive overrides. `WaitForCustomStatusAsync(metadata => ...)` polls SDK metadata and returns the matching snapshot; inspect status through `metadata.ReadCustomStatusAs<T>()`. See the in-flight status example in [the full batch test](../tests/UnitTestEx.Azure.Functions.Durable.Test/FluentBatchOrchestrationTest.cs).

`WaitForCompletionAsync` returns an assertor even for failed orchestration metadata; a completed wait does not mean orchestration success. Use `AssertCompleted()`, `AssertOutput(expected, pathsToIgnore)`, or `AssertFailed().AssertFailureCausedBy<TException>()`. `Output`, `Status`, `Metadata` and `FailureDetails` remain accessible. Failure details are SDK `TaskFailureDetails`, including nested causes, not rethrown original activity exceptions.

Expectations such as `test.ExpectSuccess().ExpectLogContains(...)` run after completion diagnostics and before the optional assertion callback. For a failed run, expectations receive a `DurableTaskOrchestrationException` containing its SDK metadata. Callback exceptions propagate unchanged. Use `test.Host.Client` for advanced SDK operations, including events addressed to a child instance; these escape hatches are not additional Functions-runtime guarantees.

## Activity and child retries

Activity calls carrying `TaskOptions.FromRetryPolicy(...)` use the SDK host's real retry behavior, including retry delays and exhaustion. The [ordered-response retry test](../tests/UnitTestEx.Azure.Functions.Durable.Test/FluentBatchOrchestrationTest.cs) (`DurableRetryConsumesNextScriptedResponse`) throws on the first attempt, returns `"recovered"` on the second, asserts the completed output and verifies exactly two activity invocations and consumption of both responses.

The [full host test](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskHostTest.cs) also runs the real `BatchOrchestration.ProcessBatch` policy: one failure recovers on attempt two; repeated failures stop after three total attempts and leave a failed orchestration with the nested activity failure details. The fan-out/fan-in showcase above does not trigger retries.

Each retry consumes another mock response and counts as another registered activity invocation. Use `ActivityMock.InOrder(...)` for successive outcomes with identical input; duplicate unused `ByMatch` predicates would be ambiguous. Retry intervals use **wall-clock time**, not virtual time, and are not shortened by the tester. These scenarios use SDK-host scheduling, not Functions worker/backend delivery.

Activity and child calls also accept `TaskOptions.FromRetryHandler(...)`. A synchronous handler can select eligible failures and bound the number of attempts:

```csharp
TaskOptions.FromRetryHandler(retry =>
    retry.LastAttemptNumber < 3 && retry.LastFailure.IsCausedBy<WorkflowRejectedException>())
```

An asynchronous handler may await durable tasks using `retry.OrchestrationContext`, including a timer before retrying. Handler code has the same determinism constraints as orchestration code: do not use arbitrary I/O, mutable external counters or `Task.Delay`. Timer waits remain real time. `LastFailure.IsCausedBy<T>()` checks that failure's type; walk `InnerFailure` when a child failure wraps the activity's original cause. See the custom-handler scenarios in [activity tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/FluentBatchOrchestrationTest.cs) and [child tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/SubOrchestrationRetryTest.cs).

## Continue as new

Call `context.ContinueAsNew(newInput, preserveUnprocessedEvents: false)` to start a new generation with serialized input and a fresh history under the same instance ID, discarding buffered events. Return immediately afterward.

**The pinned SDK host cannot preserve buffered events across continuation**, including when preservation is requested through the default `true` argument. The host drops the SDK's carryover self-events ([microsoft/durabletask-dotnet#844](https://github.com/microsoft/durabletask-dotnet/issues/844)). The fluent context emits a replay-safe warning when preservation is requested, but forwards the call unchanged; it does not silently fake delivery or resend events. Use the [real Functions integration tier](#real-functions-workerbackend-integration) for preservation behavior.

The fluent run spans generations. `WaitForCompletionAsync` and output assertions use the terminal generation, and `Metadata.ReadInputAs<T>()` reads that generation's input, not necessarily the initially scheduled input. Activity counts and mock-response consumption accumulate across the whole run.

Use an explicit stopping condition or terminate through `run.Host.Client` for an indefinitely continuing orchestration. Completion waits remain bounded and timers remain wall-clock. This feature belongs to the SDK host, not `VirtualTimeOrchestrationContext`. See [continuation examples](../tests/UnitTestEx.Azure.Functions.Durable.Test/ContinueAsNewTest.cs).

## Real activities and application DI

By default the fluent builder registers delegates explicitly. A delegate may invoke a real static method, resolve an instance with application services, or substitute behavior. For an instance activity requiring scoped services and an optional context:

```csharp
// Imports: Microsoft.Extensions.DependencyInjection and UnitTestEx.Azure.Functions.
// Supply this delegate to .Activity<WorkItem, ItemResult>(...).
async (_, item) =>
{
    using var scope = functions.Services.CreateScope();
    var activity = ActivatorUtilities.CreateInstance<WorkflowActivities>(scope.ServiceProvider);
    return await activity.ProcessItem(item, new TestFunctionContext(scope.ServiceProvider));
}
```

This is the arrangement exercised in [`DurableTaskHostTest`](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskHostTest.cs), not worker-created `FunctionContext` or trigger middleware execution. `.ConfigureHostServices(...)` configures the separate SDK host, not the captured application's service collection.

## Typed orchestration instances

Register a `TaskOrchestrator<TInput,TOutput>` instance explicitly; the builder infers its input/output types and retains the same SDK execution, timer warnings, expectations and managed diagnostics as function delegates:

```csharp
using var functions = FunctionTester.Create<WorkflowActivities>();
using var scope = functions.Services.CreateScope();
var orchestrator = ActivatorUtilities.CreateInstance<ClassBasedEchoOrchestrator>(scope.ServiceProvider);
await using var test = await functions.DurableTask()
    .Orchestrator("ClassBasedEcho", orchestrator)
    .Activity<string, string>("ClassBasedEchoActivity", (_, input) => $"processed:{input}")
    .StartAsync("hello");

await test.WaitForCompletionAsync(assert: result => result.AssertOutput("processed:hello"));
```

The example uses [`ClassBasedEchoOrchestrator`](../tests/UnitTestEx.Azure.Functions.Durable.Test/ClassBasedEchoOrchestrator.cs). `.SubOrchestrator(name, instance)` also registers a typed child from either an input or no-input parent builder.

Instances registered with these typed overloads are caller-owned and reused during replay and continuation. Keep their dependencies and DI scope alive until after the run is disposed; keep durable state in input/history rather than mutable instance fields. These overloads do not discover SDK `TaskOrchestrator` classes. Use the low-level `StartDurableTaskTestHostAsync` registry callback for SDK type/factory registration instead.

### Opt-in activity and orchestration self-discovery

Call `.WithSelfDiscovery()` on `DurableTaskTestBuilder` **before** `.Orchestrator(...)` or `.StartHostAsync()` to discover activity and orchestration methods only in `typeof(TEntryPoint).Assembly`, where `TEntryPoint` is the parent `FunctionTester<TEntryPoint>` marker. `.WithSelfDiscovery<T>()` adds methods from `typeof(T).Assembly`; `T` selects an assembly, not just that type. Referenced assemblies are never scanned automatically. Multiple calls compose and repeated discovery is idempotent.

For the same batch as the explicit showcase, omit forwarding delegates for normalization, total calculation and the child. The real child and its journal activities are discovered:

```csharp
await using var test = await functions.DurableTask()
    .WithSelfDiscovery()
    .Orchestrator<BatchRequest, BatchResult>(nameof(BatchOrchestration.ProcessBatch), (context, _) => BatchOrchestration.ProcessBatch(context))
    .Activity<WorkItem, ItemResult>(nameof(WorkflowActivities.ProcessItem), processItems.InvokeAsync, configure: options => options.Times(Times.Exactly(3)))
    .StartAsync(request);
```

The [showcase tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskShowcaseTest.cs) include explicit registrations, discovery with an explicit child replacement, and discovery of the real `FinalizeBatch` child and its `RecordWorkflow` and `PublishWorkflow` activities. All three replace `ProcessItem` to control fan-out. Explicit root `.Orchestrator(...)`, child `.SubOrchestrator(...)` and `.Activity(...)` registrations always take precedence. Conflicting discovered Function names within the same handler kind fail during discovery, even if a later explicit handler would replace that name.

Class-based `[DurableTask]` tasks are discovered alongside Function methods. The `[Function]` wrappers that the `Microsoft.DurableTask.Generators` source generator emits for them (in `Microsoft.DurableTask.GeneratedDurableTaskExtensions`) are skipped: the class is the real task, and a class activity's constructor dependencies resolve from its per-invocation application scope. Only those generator wrappers are skipped; genuine duplicates between user-authored Functions and classes still fail. See the [generator tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/GeneratedTaskDiscoveryTest.cs).

Discovery accepts public static/instance `[Function]` methods with exactly one `[ActivityTrigger]` input, plus `FunctionContext` and/or `CancellationToken` parameters. Supported returns are synchronous values, synchronous `void`, `Task`, `Task<T>`, `ValueTask` and `ValueTask<T>`; generic methods, `async void` and unsupported parameter/return shapes fail before host startup. Activities without an explicit override run production code, potentially including database writes and message publication; discovery is deliberately opt-in.

Every invocation creates and asynchronously disposes an application DI scope. Instance methods resolve their activity type from that scope if registered, otherwise construct it with `ActivatorUtilities` and dispose the constructed instance separately. Registered singleton lifetimes remain application-owned. Supplied `TestFunctionContext` exposes the invocation's scoped services; worker binding/trace/retry metadata is not synthesized. Supplied cancellation tokens are non-cancelable because the pinned SDK activity context has no cancellation token; orchestration termination does not cancel running activity code.

For discovered orchestrations, public static/instance `[Function]` methods must accept only an `[OrchestrationTrigger] TaskOrchestrationContext` and return `Task` or `Task<T>`; other signatures fail during discovery. `.Orchestrator(...)` explicitly selects the root for a directly started test; a starter session can instead schedule a discovered root by name. The SDK host cannot infer the type used by `context.GetInput<T>()` from a context-only signature: discovered handlers receive SDK-deserialized `object` input, then the adapter converts it to the requested type with the SDK worker's configured data converter. JSON inputs retain their raw JSON; custom converters must support this object-to-typed conversion. This remains SDK-host serialization, not Functions worker binding.

An instance child is resolved or constructed lazily in an application DI scope per orchestration instance. Its instance and scope remain alive across replay and `ContinueAsNew` until the test run is disposed; separate children get separate scopes. The tester disposes adapter-created instances and scopes, but registered singletons remain application-owned. Avoid mutable instance state or nondeterministic service calls: replay re-executes orchestration code. Timer and continuation warnings are retained.

Discovered activities do not add implicit call-count expectations; `.Activity(..., configure: options => options.Times(...))` retains explicit verification when needed. Discovery adapts method bodies to SDK execution: it does **not** run Functions middleware, binding conversion, output bindings, worker delivery or runtime function discovery.

### Test a starter function

Use `StartHostAsync()` when the application starter, rather than the test builder, schedules the orchestration. It starts no orchestration itself. Pass `session.Client` explicitly to the function, and observe an instance ID known to the test:

```csharp
using var functions = FunctionTester.Create<WorkflowActivities>();
await using var session = await functions.DurableTask().WithSelfDiscovery().StartHostAsync();
var message = functions.CreateServiceBusMessageFromValue(new BatchRequest("batch-7", [new("A", 10m)]));
var actions = functions.CreateWorkerServiceBusMessageActions();

(await functions.ServiceBusTrigger<BatchStarter>()
    .RunAsync(starter => starter.StartBatch(message, actions, session.Client))).AssertSuccess();
actions.AssertComplete();

await using var run = session.Observe<BatchResult>("batch-7");
await run.WaitForCompletionAsync(TimeSpan.FromSeconds(10),
    result => result.AssertOutput(new BatchResult("BATCH-7", 20m, [new("A", 20m)])));
```

The [starter tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableStarterTest.cs) use the [sample starter](../tests/UnitTestEx.Azure.Functions.Durable.Test/BatchStarter.cs), which chooses the instance ID from the request. If the application generates an ID, obtain it from the starter's response or another application-provided mechanism; observation does not infer it. `Observe<T>()` neither schedules nor owns the host. Dispose the observed run, then its session, then the `FunctionTester`; disposing a run does not stop its session. Use `.ConfigureRegistry(...)` before `StartHostAsync()` to register SDK handlers that override discoveries. SDK registry handlers do not add fluent activity-count expectations.

The same starter can instead receive a mock `DurableTaskClient` to verify its scheduling arguments without executing the workflow. Both approaches call the function method directly: neither performs Service Bus delivery nor the Functions `[DurableClient]` binding. The session's client is the SDK test-host client, not the production Functions-bound client.

## Timers and virtual time

**The SDK host has no supported virtual clock.** Supported clock control is requested in [microsoft/durabletask-dotnet#843](https://github.com/microsoft/durabletask-dotnet/issues/843). Its orchestration timers use wall-clock time; the fluent function-based registrations forward timers unchanged and emit a replay-safe warning. Neither injecting `TimeProvider` nor using `.After(...)` controls engine timers. Never silently shorten production delays. An explicit short timeout input tests that short value; an external event winning a 24-hour race tests the event path, not the eventual 24-hour timeout.

For method-level timer/event tests only, `VirtualTimeOrchestrationContext.AdvanceBy(...)` can advance a long timeout without waiting. Its [tests](../tests/UnitTestEx.Azure.Functions.Durable.Test/ApprovalVirtualTimeTest.cs) cover the real approval body, but the context has no durable engine, serialization boundary, history or replay (`IsReplaying` is always false). It is not interchangeable with the host and cannot run the batch orchestration.

## Output, lifetime and running the example

Completion and timeout reports have `=== BEGIN DURABLE ORCHESTRATION TESTER ===` / `=== END DURABLE ORCHESTRATION TESTER ===` bookends with blank lines inside and outside. Reports show identity, serialized input, captured logs, elapsed time, status, custom status/output and nested failure details when available. Terminal output appears once per run; arranged expectations are written inside the bookends after `RESULT >` (matching other testers), and assertion callbacks run afterwards. SDK lifecycle output may appear separately; it is not suppressed or merged into a guaranteed chronology.

A completion timeout reports the last observable status without claiming orchestration failure; metadata retrieval has an additional 250 ms bound. It does not terminate the orchestration. Logs retained at timeout remain available to later expectations, and a later terminal wait still writes its terminal report. Start/custom-status waits do not produce completion reports.

Use `await using` for the run, `using` for the activity mock and owning FunctionTester. Host disposal does not cancel activity/child work; tests with user-owned blocking work must arrange their own cleanup. Do not run independent orchestration runs concurrently against one FunctionTester when relying on its shared captured-log assertions.

Run the showcase from this checkout on .NET 10 (restore the test project for that target first if its assets are missing):

```powershell
dotnet test tests\UnitTestEx.Azure.Functions.Durable.Test\UnitTestEx.Azure.Functions.Durable.Test.csproj --no-restore -f net10.0 -p:GeneratePackageOnBuild=false --filter FullyQualifiedName~DurableTaskShowcaseTest
```

No Functions worker, Core Tools, storage emulator or external Durable backend is required. The in-memory host does start local HTTP/gRPC infrastructure. The repository uses project references in its [Durable test project](../tests/UnitTestEx.Azure.Functions.Durable.Test/UnitTestEx.Azure.Functions.Durable.Test.csproj).

## Real Functions worker/backend integration

The separate [`UnitTestEx.Azure.Functions.Durable.Integration.Test`](../tests/UnitTestEx.Azure.Functions.Durable.Integration.Test) project and [`UnitTestEx.Aspire.Durable.AppHost`](../tests/UnitTestEx.Aspire.Durable.AppHost) run the existing sample through **Core Tools, its real .NET 10 isolated worker, the Durable Functions extension and the Azure Storage provider backed by Azurite**. No application startup changes, substituted activities, SDK test-host dependency or test-only starter function are required.

| Scenario | Real application path and assertions |
|---|---|
| Batch | `ProcessBatch` invokes normalization, three item activities, aggregation and the instance `FinalizeBatch` child, including journal record/publish activities. Assert `BATCH-7`, amounts 20/40/60 in A/B/C order, total 120, final custom status and worker/journal logs. |
| Recovery | `RecoverWorkflow` catches the real `RejectWorkflow` activity failure and returns `Declined`, with matching custom status. Expected error-level logs are permitted only in this failure fixture. |
| Approval | Start `AwaitApproval` with its unchanged 24-hour timeout, observe `Running`, send `Approved` through the extension's HTTP endpoint and assert approval completion. This tests event delivery, not eventual 24-hour timer completion or virtual time. |
| Continuation | Buffer an external payload before `ContinueAsNew`, then assert preservation or discard through the real extension and storage provider, including the next generation's input and output. |

Tests first verify indexed functions through `WaitForFunctionsAsync`. They use the extension's [documented HTTP management API](https://learn.microsoft.com/en-us/azure/azure-functions/durable/durable-functions-http-api) to schedule instances, poll terminal state, send events and purge completed parent history. The returned management URLs are restricted to the test host. A missing initial status is retried because scheduling can be acknowledged before storage exposes the instance; other unexpected responses report their bodies. Polling is bounded, and failed terminal states are asserted rather than treated as successful completion.

Each test owns a fresh AppHost, random task hub and nonpersistent Azurite **3.37.0** container. This emulator supports the extension's Blob REST API version without disabling API-version validation. AppHost disposal stops its worker and removes its container, including child history or pending timer data, even when an assertion fails. No shared storage account or persistent mount is used. Test-only configuration reduces **storage queue polling** to one second; application timer durations are not shortened. Host diagnostics retain the worker and storage console output for failure context.

This suite requires **Azure Functions Core Tools v4 and an Aspire-compatible container runtime**. It uses ports **7073 and 11000–11002**; do not run concurrent copies on the same execution host. The test project and hosted application both target .NET 10.

PR CI runs the integration job automatically. For a manual CI run, enable it with **`durable-integration: true`** (the manual-dispatch default is false):

```powershell
gh workflow run ci.yml --repo Avanade/UnitTestEx -f durable-integration=true
```

This is local-emulator integration, not deployed Azure authentication, scale, reliability or publishing-service coverage. The sample journal still only logs. The in-memory suite and method-level context remain separate and container-free.

## Support matrix

**Direct invocation**, **SDK host**, **method-level context** and **Functions integration** are different test paths, not interchangeable engines. Choose the path that exercises the behavior your test needs.

| Durable Functions type or capability | Test API and behavior | Limitations |
|---|---|---|
| **Activity functions - direct invocation** | `FunctionTester.Trigger<T>()` invokes static/instance activity methods with sync/async returns, typed inputs, application DI, supplied `FunctionContext`, captured logs and original exceptions. See [`DurableActivityTest`](../tests/UnitTestEx.NUnit.Test/DurableActivityTest.cs). | No Functions worker, binding conversion, runtime delivery or Durable activity-failure translation. |
| **Function-based orchestration methods - SDK host** | Explicit root registration or opt-in discovery of context-only root/child methods. Explicit registrations override discovery; per-instance scopes remain alive across replay. | No Azure Functions worker/runtime, trigger pipeline or extension input converters. Discovery is opt-in and limited to selected assemblies; typed context input uses the SDK converter. |
| **SDK class-based tasks - SDK host** | Explicit typed root/child instances, opt-in class discovery and SDK registry callbacks retain input/output, scoped DI, diagnostics and failures. See [`ClassBasedOrchestrationTest`](../tests/UnitTestEx.Azure.Functions.Durable.Test/ClassBasedOrchestrationTest.cs) and the [host-neutral guide](./durable-task.md). | Caller owns explicitly supplied instances; tester-owned task scopes survive replay. No DTS/Functions class-based worker parity. |
| **Activity calls from an orchestration - SDK host** | Explicit delegates invoke real activities or supply mocks. Opt-in `WithSelfDiscovery()` / `WithSelfDiscovery<T>()` registers selected-assembly worker activities with per-invocation application scopes and context; explicit handlers override discoveries. SDK retry policies apply to failed attempts. | No Functions worker, middleware or binding conversion. Explicit delegates own their contexts/scopes; discovered handlers own invocation scopes. Discovered activities have no implicit count expectations. Retry delays use wall-clock time. |
| **Sub-orchestrations - SDK host** | `SubOrchestrator(...)` registers real or substitute child delegates; opt-in self-discovery runs supported child methods. SDK success/failure, retry and nested-failure handling applies. | Parent termination does not cancel child work. The virtual-time context rejects child calls. |
| **Fan-out/fan-in - SDK host** | `ActivityMock` controls response completion while `Task.WhenAll` preserves input/task order. See the [commented showcase](../tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskShowcaseTest.cs). | Handler completion is not engine result-processing order. Mocked activity and child bodies are not executed. |
| **Activity mocks and verification** | `ActivityMock.ByMatch` requires exactly one unused matching plan; `InOrder` consumes plans by handler arrival. Responses complete immediately, after a real delay or on release. `mock.Verify()` checks plan consumption; `run.Verify()` checks registered activity counts. | No implicit fallback, plan reuse or automatic verification. Retries consume extra plans. Disposal cannot stop a synchronous factory already executing. Delays are not virtual time. |
| **Durable timers - two distinct behaviors** | Host timers use real time with replay-safe warnings. `VirtualTimeOrchestrationContext.AdvanceBy(...)` advances method-level timer waits without sleeping. See [`ApprovalVirtualTimeTest`](../tests/UnitTestEx.Azure.Functions.Durable.Test/ApprovalVirtualTimeTest.cs). | No host virtual clock. The context has no engine timer history/replay; due timers fire before `AdvanceBy` returns and atomic same-deadline arbitration is not modeled. |
| **Configurable timeout values - application design option** | Supply serializable durations through orchestration input, such as `ApprovalRequest.Timeout`. | A shorter input is a different value, not virtual time. `TimeProvider` does not control `CreateTimer`. Prefer stable input/versioned values over mutable options in replayed code. |
| **External events and timer/event coordination** | Use SDK-host `RaiseEventAsync` or method-level context `RaiseEvent`/`AdvanceBy`; the host buffers early events. | The context helper completes the most recent same-name wait and is not an engine event-delivery contract. Do not depend on exact same-deadline event/timer ordering. |
| **Cancellation** | The method-level context accepts cancellation tokens for timer/event waits. SDK client access permits orchestration termination. | The pinned `TaskActivityContext` has no cancellation-token property. Parent termination does not imply activity/child cancellation; clean up caller-owned work explicitly. |
| **Replay and determinism - SDK host** | SDK history replay and `NonDeterministicOrchestrationException` for divergent durable calls. See [`ReplayDeterminismTest`](../tests/UnitTestEx.Azure.Functions.Durable.Test/ReplayDeterminismTest.cs). | The virtual context never replays. The host is not a universal invalid-await detector; follow Durable orchestration constraints and use the upstream analyzer. |
| **Input/output serialization and failures - SDK host** | SDK serialization for inputs/outputs and nested `TaskFailureDetails` for activity/child failures. | Host options expose no serializer/`DataConverter` setting. This is SDK serialization, not Functions extension conversion. The virtual context has no boundary serialization. |
| **Custom status - SDK host** | Set, inspect and clear status through `SetCustomStatus`, `WaitForCustomStatusAsync` and `ReadCustomStatusAs<T>()`. | Status is SDK-host metadata, not a Functions HTTP status endpoint. |
| **`ContinueAsNew` - SDK host** | New generations with serialized input and discard semantics. Completion uses final-generation output/metadata; activity counts span generations. | Buffered-event preservation is unsupported by the pinned host and requests emit a warning. Return immediately after the call. No continuation/history-reset model in the virtual context or host virtual clock. |
| **Custom retry handlers - SDK host** | Synchronous/asynchronous SDK handlers for activity and child calls, using failure details, attempt numbers and durable waits. | Handler code must be deterministic. Nested child failure details require explicit traversal; timer waits remain wall-clock. |
| **Entities and durable HTTP** | Outside the Durable tester's higher-level supported surface; use Functions-runtime integration for extension behavior. | No built-in SDK-host entity-testing/HTTP implementation or method-level context support. |
| **Client/start/status operations - SDK host** | `StartAsync` schedules a root directly; `StartHostAsync` exposes an SDK client to a directly invoked starter and `Observe<T>` wraps its known instance ID. Bounded waits, typed events, output/failure assertions and SDK-client access are available. | Not worker trigger delivery/binding, production `DurableTaskClient` behavior or HTTP status endpoints. A completion timeout is not orchestration failure or termination. |
| **Host lifecycle - SDK host** | Dispose the host/run with `await using`; terminate instances through the SDK client. | Not worker shutdown or Azure cleanup. Disposal does not wait for or cancel blocked delegates. |
| **Functions worker, bindings and backend integration** | Separate [Core Tools/Azurite scenarios](#real-functions-workerbackend-integration) for real batch activities/child, failure recovery, approval-event delivery and continuation with buffered-event preservation/discard. | Requires Core Tools and a container runtime. Local emulator integration does not cover deployed Azure authentication, scale or reliability. |

## Build and test configuration

The [workflow](../.github/workflows/ci.yml) runs independent framework jobs and uploads test results even when a job fails. The Functions integration job runs automatically on PRs; manual dispatch enables it through `durable-integration`.

| Project or suite | Frameworks |
|---|---|
| Libraries and core MSTest/NUnit/xUnit suites | .NET 8/9/10/11 |
| Aspire MSTest/NUnit/xUnit suites | .NET 10/11 |
| Dedicated Durable orchestration/context suite | .NET 10/11 |
| Fixed Aspire AppHosts, resources and Durable Functions integration | .NET 10 |

## Dependency and framework boundary

Both Durable libraries target **.NET 8, 9, 10 and 11**. The host-neutral and Functions Durable test suites target **.NET 10/11**; real Functions integration uses **.NET 10**.

The host-neutral project pins Microsoft's preview `Microsoft.DurableTask.InProcessTestHost` **exactly**, and sets a minimum version for Abstractions, Worker and Client; the package's dependency list is authoritative. The minimum avoids the host's older, binary-incompatible transitive SDK selection while permitting newer SDK releases. Where the Microsoft host lacks an asset for a target framework, NuGet's nearest-framework selection applies.

Both testing modes share the host-neutral dependency graph. The Functions facade references regular-version `UnitTestEx.Azure.Functions` and preview `UnitTestEx.DurableTask`; the existing Functions package does not acquire a Durable dependency. NuGet package versioning adds `-preview` to the shared base version without changing numeric assembly versioning. Real task dependencies belong in `tester.ConfigureServices(...)`; the low-level `configureServices` callback configures only the separate SDK host. See [architecture and design](./azure-durable-functions-design.md).
