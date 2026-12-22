# Change log

Represents the **NuGet** versions.

## v7.3.0
- *Enhancement:* Added `RequiredValue` to value and typed HTTP response assertors to access a value while asserting it is not `default`.

## v7.2.1
- *Security:* Updated `YamlDotNet` from 18.1.1 to 18.1.2, the first version patched for [GHSA-r5w3-c3gf-w53h (CVE-2026-142212)](https://github.com/advisories/GHSA-r5w3-c3gf-w53h).
- *Build:* The Durable Functions samples now use the shared runtime's `System.Text.Json` on .NET 10 and 11 instead of redundant package references. The patched package pin remains on .NET 8 and 9.

## v7.2.0
- *Enhancement:* Added stateful `HttpMock` scenarios to both `MockHttpClient` and `AspireHttpMockClient`, including named transitions, multiple source states, state reads/waits, explicit reset, and per-transition verification. The shared `IHttpMockClient` contract is implemented by both tiers.
- *Enhancement:* Added public Aspire `ApplyMappingAsync` for verifiable raw WireMock.Net mappings, request-journal helpers (`ReceivedAsync` and `AssertNoUnmatchedRequestsAsync`), and `VerifyEventuallyAsync` for asynchronous request verification.
- *Enhancement:* Moved shared HTTP scenario state and contracts to the root `UnitTestEx` namespace to avoid the `MockHttpClientFactory` namespace collision. Added `WithJsonBodyPartial` with optional ignored paths to both HTTP-mocking tiers and scenario transitions, preserving the existing `WithJsonBody` behavior.
- *Enhancement:* Added `WithQuery(name, value)` query parameter matching to requests and scenario transitions in both HTTP-mocking tiers and the shared contracts. Matching is order-independent, ignores additional parameters and URL-decodes values consistently with WireMock.Net.
- *Enhancement:* Aspire scenario defaults handle WireMock.Net's `null` initial state and preserve state when a transition omits its destination. Existing response-sequence mappings are posted together to avoid partial registration.
- *Enhancement:* Aspire scenario state timeouts include a bounded, best-effort summary of recent unmatched WireMock.Net requests, without bodies, headers or query values.
- *Build:* Aligned WireMock.Net RestClient, Shared and MockHost server to 2.36.0; removed the obsolete Humanizer 3.0.10 pin. Aspire.Hosting 13.6.5 no longer depends on Humanizer, and restore without the pin resolves WireMock's Humanizer dependency to 2.14.1 without NU1608/NU1605 conflicts. Added a patched `Microsoft.Bcl.Cryptography` pin for the MockHost's WireMock server dependency.
- *Documentation:* Added stateful scenario guidance for both HTTP-mocking tiers, including raw mapping and request-journal usage.

## v7.1.0
- *Security:* Updated `Microsoft.AspNetCore.Mvc.Testing` and `System.Memory.Data` to the latest per-framework patches (which also removes the vulnerable transitive `System.Text.Json` from `UnitTestEx` net8.0) and pinned patched `System.Text.Json` in `UnitTestEx.Azure.Functions` and `UnitTestEx.Aspire` (10.0.16; net11.0: 11.0.1) for GHSA-8g4q-xg66-9fp4, GHSA-jhxf-6qff-p2jg and GHSA-mr7c-36pq-2g89. Both Durable Functions samples share those JSON pins and extension-host overrides for `Microsoft.AspNetCore.Mvc.Core` and `Microsoft.AspNetCore.Mvc.Formatters.Json` (2.3.15) and `Microsoft.AspNetCore.WebUtilities` (2.3.14). Updated other sample/test dependencies, including `Microsoft.AspNetCore.Mvc.NewtonsoftJson` (GHSA-ffhp-5cmr-mj35), and updated `YamlDotNet` to 18.1.1 (CVE-2026-142212).
- *Enhancement:* Added host-neutral `UnitTestEx.DurableTask` (`7.1.0-preview`) for Generic/API/Functions testers. `DurableTask()` creates its fluent SDK-host builder on the existing tester. Includes SDK class discovery, application registry callbacks, scoped DI, activity mocks/verification, managed diagnostics and the separate method-level virtual-time context.
- *Enhancement:* `UnitTestEx.Azure.Functions.Durable` `WithSelfDiscovery()` combines Functions attribute methods with class-based discovery, skipping the `[Function]` forwarders emitted by the `Microsoft.DurableTask.Generators` source generator for `[DurableTask]` classes (the discovered class is the real task, resolved with application-scoped dependencies; a forwarder whose class was not discovered fails clearly); genuine user-authored duplicate names still fail.
- *Enhancement:* Concrete closed SDK task classes are discovered by `[DurableTask]` name (falling back to the type name when the attribute is unnamed) or type name in explicitly selected assemblies. Explicit handlers override discoveries; abstract/open generic classes and duplicate names fail early. Real activities own async invocation scopes (released on completion or failed construction, never underneath a still-executing activity; an activity scheduled after its run is disposed is rejected), and orchestration scopes survive replay/continuation until run/session disposal, with a fresh orchestrator object per execution episode as created by the SDK worker. Task factories may resolve keyed services. DI-owned tasks (including those resolved through service collections) and tasks returned by user factory delegates are never disposed by UnitTestEx; only tasks the SDK creates from a registered type are. Explicitly registered activities fall back to the SDK host's invocation services (`ConfigureHostServices`/`configureServices`) for dependencies the application does not provide (including empty `IEnumerable<T>` dependencies), preserving the 7.0 behavior. Application registry callbacks preserve orchestrator/activity version identities (`AddOrchestrator`/`AddActivity` with a `TaskVersion`).
- *Enhancement:* Run/session APIs support external-event delivery, bounded custom-status and runtime-state waits, and a separate in-memory host service configuration.
- *Enhancement:* `UseDurableTask()` tester configuration removes only the application's own `AddDurableTaskWorker` hosted service(s) (for example a Durable Task Scheduler worker) when the host is built; other hosted services still run and the host is never reset. `DurableTask()`/`StartDurableTaskTestHostAsync` (including `FunctionTester`) throw with guidance when the host's final registrations contain a worker hosted service without it (revalidated on every run/session start); `UseDurableTask(removeWorkers: false)` keeps the worker deliberately. Hosts without their own worker, including existing Functions Durable tests, are unaffected. `ConfigureRegistryFromHost()` replays the host's own `AddTasks(...)` registrations for the selected worker name through the standard options pipeline (named configure, post-configure and validation), failing when that worker has none. The host's `DurableTaskClient` is not rerouted; each run/session owns its in-memory backend, so shared-fixture tests can reuse instance IDs without leakage.
- *Compatibility:* `UnitTestEx.Azure.Functions.Durable` (`7.1.0-preview`) is a thin Functions entry-point/attribute-discovery layer over the new package. Shared public namespaces and type forwards preserve existing APIs. In-process host is pinned exactly to `0.2.3-preview.1`; Abstractions, Worker and Client require a minimum of `1.28.0` (newer SDK releases are permitted; an unsupported registration shape for injected orchestrators fails explicitly).
- *Fix:* Durable run expectations are written inside the `=== BEGIN/END DURABLE ORCHESTRATION TESTER ===` bookends (after `RESULT >`), including when an expectation fails.
- *Fix:* In-memory Durable hosts start on an OS-assigned free port (retrying the residual bind race) instead of the upstream host's random, unchecked port, which intermittently failed with "address already in use" under parallel/CI load. `DurableTaskTestHostFactory.StartAsync(...)` provides the same behavior when using the upstream `DurableTaskTestHost` directly. Registry validation runs before startup; `ConfigureServices` runs on the SDK's actual worker service collection without a dry run. Discovered and registry-backed tasks reject new invocations after run cleanup begins. Replaced orchestrator objects owned by the tester are retained until teardown only when they need disposal.
- *Fix:* `UnitTestEx.Aspire` `BeforeStart`/`WithAspireTester<TAppHost>.OnBeforeStartAsync` callbacks now complete before any AppHost resource starts. Aspire's `DistributedApplicationTestingBuilder` runs the AppHost entry point's own `Run()`/`StartAsync()` on a separate thread as soon as `Build()` returns, so resources previously started concurrently with the callbacks (for example against un-migrated databases or missing Service Bus entities). The tester now gates that start, before `BeforeStartEvent`, lifecycle hooks or the host start, until the callbacks finish; a failing callback cancels it. A callback that waits for a resource (which previously only appeared to work because of the race) now blocks until its timeout; move such waits to `AfterStart`. The [Aspire guide](./docs/aspire.md) now notes that AppHost code after `Build()` does run under a test, concurrently with `AfterStart`.
- *Documentation:* Added the [host-neutral Durable guide](./docs/durable-task.md), package README/skill and Generic/API fixture examples. SDK-host tests do not prove DTS/Functions runtime or serializer/backend parity; timers retain wall-clock behavior. Regular packages remain stable-versioned at `7.1.0`. Package README/skill links now target `main` documentation instead of release tags.

## v7.0.0
- *Breaking:* Test-framework integration and shared tester fixtures are framework-neutral and provided by core `UnitTestEx`; separate `UnitTestEx.NUnit`, `UnitTestEx.MSTest`, and `UnitTestEx.Xunit` adapter packages are no longer published or required.
  - Runtime detection infers xUnit v2/v3, NUnit v4/v5, or MSTest v3/v4 from the loaded test-framework assemblies. Other frameworks can provide integration with a custom `TestFrameworkImplementor` registered globally/locally or supplied through a tester factory.
  - `TestSetUp.TestFramework` selects a framework with the `TestFramework` enum.
  - `UnitTestBase` is in `UnitTestEx.Abstractions`; `WithApiTester<T>`, `WithGenericTester<T>`, and `ApiTestFixture<T>` are in `UnitTestEx`. Tester fixture bases provide lazy `OnConfiguration()` and `OnDispose()` hooks.
  - Direct `ApiTester`, `GenericTester`, `FunctionTester`, and `AspireTester` creation accepts a per-test output sink. Explicit `TestFrameworkImplementor` factories take precedence and remain responsible for output handling; xUnit output capture uses the runner's helper passed to a neutral base class or `WithFunctionTester<TEntryPoint>`.
- *Enhancement:* Added the optional `UnitTestEx.Azure.Functions.Durable` preview package (`7.0.0-preview`), with fluent SDK-host orchestration tests, activity mocks, invocation verification, managed diagnostics and a separate method-level virtual-time context. Includes a representative Functions sample, direct activity tests and a [commented showcase](./tests/UnitTestEx.Azure.Functions.Durable.Test/DurableTaskShowcaseTest.cs); see the [Durable guide and support matrix](./docs/azure-durable-functions.md).
  - Durable SDK-host testing supports explicit fluent typed root/child instances, `ContinueAsNew` generations without buffered-event preservation, and custom activity/child retry handlers. Instances and application DI scopes remain caller-owned; engine timers retain wall-clock behavior. Preservation requests emit a warning about the pinned host's [event-loss limitation](https://github.com/microsoft/durabletask-dotnet/issues/844); the real Functions integration tier includes preservation/discard scenarios.
  - Opt-in `WithSelfDiscovery()` / `WithSelfDiscovery<T>()` discovers activity and context-only orchestration methods in explicitly selected assemblies. Explicit handlers override discoveries; activity invocation scopes and orchestration scopes are tester-owned. Showcase variants include explicit handlers, a child override and a real discovered child with its activities.
  - `StartHostAsync()` exposes an SDK-host client before scheduling so directly invoked starter functions can start discovered workflows. `Observe<TOutput>(instanceId)` provides existing fluent assertions for a known instance; this does not emulate worker bindings or trigger delivery.
- *Enhancement:* Added `net11.0` targets alongside .NET 8, 9 and 10, with matching ASP.NET Core dependencies and CI coverage.
- *Documentation:* Each published package includes a package README and a focused, version-matched agent skill under `skills/`. Added [AI discovery guidance](./docs/ai-support.md) and root contributor instructions; restoring packages does not activate skills or modify consumer repositories.
- *Fix:* Framework fixture bases honor registered factories, restore nested test contexts, and bind generic testers after installing per-test output. Explicit output on direct testers overrides automatically detected ambient output. NUnit failures respect multiple-assert scopes, and xUnit can construct shared API fixtures.
- *Fix:* Aspire request-log capture waits for the first forwarded entry even before a resource log buffer exists. Forced flushes retain the header severity/category for delayed continuation lines; `ResetLogs()` discards that metadata without changing error-check configuration.
- *Fix:* The real Durable Functions harness pins compatible Azurite storage APIs without disabling service-version validation and retains host diagnostics for failure context.
- *Build:* Removed the `global.json` SDK pin and preview language setting; building the full repository requires the .NET 11 SDK. Migrated Functions samples to `Azure.Functions.Sdk/1.0.2`.
- *Build:* Moved fixed Aspire AppHosts and integration-test resources to .NET 10. Aspire test suites now target .NET 10 and 11; library targets remain unchanged apart from adding .NET 11.
- *Security:* Updated Aspire hosting/testing dependencies and sample AppHost SDKs to 13.6.5 for CVE-2026-120006; aligned MessagePack with Aspire's required minimum of 2.5.307.
- *Security:* Pinned the transitive `Microsoft.AspNetCore.WebUtilities` dependency in `UnitTestEx.Aspire` to 2.3.14 for CVE-2026-118750. The Durable sample's separately restored host-side extension payload still reports the advisory.

## v6.1.0
- *Enhancement:* Added `FunctionsWebhookClient(HttpClient)` for posting Functions webhook events without an Aspire fixture; the caller retains ownership of the supplied client and returned responses.
- *Enhancement:* Added framework-neutral `WithFunctionTester<TEntryPoint>` for fixture-level testing and disposal, with an optional `TestFrameworkImplementor` factory also supported by `FunctionTester.Create` and the concrete tester constructor.

## v6.0.0
- *Breaking:* Target frameworks are now `net8.0`, `net9.0` and `net10.0` only; `net6.0` and `net7.0` (both out of support) have been removed.
- *Breaking:* `UnitTestEx.Azure.Functions` supports the Azure Functions **v4 isolated worker** model only; in-process (WebJobs) support has been removed, including the `FunctionsStartup` entry point and `CreateWebJobsServiceBus*MessageActions`. See [Migrating from v5 to v6](./docs/migration-v6.md).
- *Breaking:* `UnitTestEx.Azure.ServiceBus` has been removed; its `CreateServiceBusMessage*` helpers now live in `UnitTestEx.Azure.Functions` (same `UnitTestEx` namespace).
- *Enhancement:* `FunctionTester` runs the function app's real `Program.cs` (top-level statements supported; no test-specific structure required), capturing the host at `Build()` without starting the worker; test configuration and service overrides are applied. `TEntryPoint` is any type within the function app assembly.
- *Enhancement:* `HttpTrigger<T>` supports both ASP.NET Core integration (`HttpRequest` → `IActionResult`/`IResult`) and built-in (`HttpRequestData` → `HttpResponseData`) HTTP models, asserted consistently via `HttpResponseMessageAssertor`; method and route are validated against the worker `HttpTriggerAttribute`.
- *Enhancement:* `Trigger<T>` enables any other trigger type to be tested, with `FunctionOutputAssertor` for multi-output bindings.
- *Enhancement:* Added Event Grid builders: `CreateEventGridEvent*` and `CreateCloudEvent*`.
- *Enhancement:* Added Event Hubs `EventData` builders for values, JSON, resources and raw bodies, with broker metadata support.
- *Enhancement:* Added Aspire integration coverage and documentation for a Service Bus-triggered Functions app using Microsoft's Service Bus emulator.
- *Enhancement:* `FunctionTester` now runs the function app's worker middleware pipeline (including the ASP.NET Core integration) around the invoked method, so middleware logging, short-circuiting and exception mapping can be asserted. Use `UseWorkerMiddleware(false)` to invoke the method directly.
- *Enhancement:* Added `SnapshotHttpResponse(HttpResponse)` to invocation assertors for already-written HTTP responses, without re-executing returned results; preserves buffered bytes, headers, stream ownership and position.
- *Fixed:* `TypeTester<TService>` now creates each tested service within the scope for that `Run`, preventing scoped dependencies from being reused after disposal.
- *Fixed:* UTF-8 request bodies created by `TesterBase.CreateHttpRequest` now report the encoded byte length rather than the UTF-16 character count.
- *Fixed:* `JsonElementComparer` hash codes now follow its configured semantic equality rules and tolerate valid numbers outside the decimal range.
- *Fixed:* `ApiTester` applies its test environment and settings only while the host is being built, then restores the process environment; host construction is serialized to prevent UnitTestEx API testers from racing. It also avoids building a duplicate service provider to capture `IHttpContextAccessor`.
- *Fixed:* `FunctionTester` now reads `local.settings.json` values into in-memory configuration and no longer writes a plaintext settings sidecar into the current directory.
- *Fixed:* Deferred MVC/Minimal API response conversion now restores the original response stream on success and failure rather than leaving a disposed temporary stream on the context. Content headers are preserved alongside response headers.
- *Breaking:* Added `IHttpMockRequest.WithNoBody()` (implemented by `MockHttpClientRequest` and `AspireHttpMockRequest`), which matches a request with no body: absent or zero-length. The two are indistinguishable on the wire, so both tiers treat them identically. As a result:
  - Tier 1's default (no body configured) now also matches zero-length content, where previously only `Content == null` matched.
  - The shared `IHttpMockClient.WithRequestsFromResourceAsync` loader now treats an omitted `body` as `WithNoBody()`, consistent with Tier 1's native loader. Previously it matched any body, so Aspire stubs that omit `body` no longer match requests that have one; use `body: ^` to match any non-empty body.
  - `WithAnyBody()` and `body: ^` require a non-empty body, regardless of its content; absent and zero-length bodies match `WithNoBody()` instead.
  - On Aspire, WireMock.Net does not read `GET`/`HEAD` request bodies by default. Therefore `WithAnyBody()` cannot match those methods, and `WithNoBody()` cannot enforce the no-body constraint for rules restricted exclusively to `GET`/`HEAD`. Unrestricted or mixed-method `WithNoBody()` rules apply the no-body constraint.
- *Documentation:* README restructured into a front door with a capability matrix linking to example tests; detailed documentation moved to [`docs/`](./docs).

## v5.12.0
- *Enhancement:* Added `UnitTestEx.Aspire` (NET8+) to enable testing of [.NET Aspire](https://learn.microsoft.com/en-us/dotnet/aspire/) multi-host (inter-domain) testing alongside existing in-process `WebApplicationFactory`. The API surface between the two is consistent where appropriate. 
  - `HttpClient` mocking of external dependencies is supported via `AspireHttpMockClient`, which stubs a real, out-of-process [WireMock.Net](https://wiremock.org/dotnet/) server resource - see the README's [Aspire multi-host testing](./docs/aspire.md) section for the recommended, self-hosted (Docker-free) pattern.
  - `AspireTesterBase<TAppHost, TSelf>.BeforeStart(Func<DistributedApplication, Task>)` registers a callback that runs after the `DistributedApplication` is built, but before any resource is started; this enables use cases such as running database migrations/seeding, or clearing a cache, against a pre-existing (e.g. `AddConnectionString`) resource before dependent project resources come online. `AspireTesterBase.GetConnectionStringAsync(DistributedApplication, string, CancellationToken)` resolves such a resource's connection string directly (Aspire's own `DistributedApplication.GetConnectionStringAsync` testing extension throws until the application has started, so cannot be used from within a `BeforeStart` callback).
  - `AspireTesterBase<TAppHost, TSelf>.AfterStart(Func<DistributedApplication, Task>)` registers a callback that runs once all resources have started (immediately after `DistributedApplication.StartAsync()` returns) - the natural place for `Aspire.Hosting.WaitForResourceAsync(this DistributedApplication, ...)` calls, since resources are guaranteed to exist by this point. As with `BeforeStart`, a throwing callback aborts start-up and propagates the exception. `AspireTesterBase.OnHostStartUp()` is `sealed` - it is a single-host-oriented hook that does not apply to a multi-host `DistributedApplication`; use `BeforeStart`/`AfterStart` instead.
  - `AspireTesterBase.WaitForResourceAsync(string, TimeSpan?)`/`WaitForResourceAsync(string[], TimeSpan?)` delegate to `Aspire.Hosting.WaitForResourceAsync(this DistributedApplication, ...)` extension methods, discoverable alongside `AddProject`/`WithEnvironment` etc. within an AppHost project.
  - `Aspire.Hosting.HttpMock(this DistributedApplication, string, string?, JsonElementComparerOptions?)` exposes the same fluent `AspireHttpMockClient` stubbing API directly against a started `DistributedApplication`, with no `AspireTester` required - enabling an `AppHost.cs` itself to pre-seed default request/response stubs so an exploratory/manual run (outside of any test) does not fail against an un-stubbed external dependency; see the README's [Aspire multi-host testing](./docs/aspire.md) "Pre-seeding stubs from `AppHost.cs`" subsection.
  - `AspireTesterBase<TAppHost, TSelf>.ErrorWhenLogContains(LogLevel, string[]?, string[]?)` registers a continuous, streaming check that immediately fails the test the moment any resource logs an entry at or above the specified `LogLevel` (default `Error`) - checked every time resource log activity is drained, i.e. by every `Checkpoint`/`Delay`/`Http` call, not a single end-of-test scan. This is **enabled by default** at `LogLevel.Error` without ever needing to call it - pass `LogLevel.None` to opt out entirely for a test that deliberately induces a resource-level error/failure log as its subject. Accepts `*`/`?` wildcard `exclude` (known/expected noise to suppress; always wins) and `include` (narrows rather than widens what is checked) patterns, matched case-insensitively; each call fully replaces the prior configuration rather than merging with it. Since only a *drained* log entry is checked, a trailing `Test.Checkpoint("Final log check.")` is recommended at the end of a test relying on this to also catch background/hosted-service-only activity that no other call happens to drain.
  - `AspireTesterBase<TAppHost, TSelf>.AssertLogContains(string, string?)`/`AssertLogNotContains(string, string?)` provide an immediate, one-shot positive/negative assertion (a Tier 2/3 equivalent of Tier 1's `ExpectLogContains`/`ExpectLogNotContains`) against **every** resource log entry captured for the lifetime of the test so far - across all resources, or scoped to one via the optional resource name - regardless of whether it has already been *drained* (unlike `ErrorWhenLogContains`'s `exclude`/`include`, which only ever narrow what counts as a *violation* of its own streaming check and never confirm any text was actually seen). Matched using the same `*`/`?` wildcard, case-insensitive "contains" semantics.
  - `AspireTesterBase<TAppHost, TSelf>.ResetLogs()` discards every resource log entry captured so far, across all resources, along with the drain watermarks used by `Checkpoint`/`Delay` - relevant only where an `AspireTester`/`DistributedApplication` host is deliberately reused across multiple tests (e.g. via a shared fixture), so a later test's `ErrorWhenLogContains`/`AssertLogContains`/`AssertLogNotContains` checks are not tripped up (or falsely satisfied) by an earlier test's log activity. Deliberately explicit rather than automatic, since Tier 2/3 has no single per-test Act boundary to hang an automatic reset off, and background/hosted-service activity occurring between calls is exactly what this capture exists to surface.
  - `WireMockConsole.RunAsync` builds an `AspireWireMockServerSettings` - a plain `WireMockServerSettings` subclass (`WireMock.Net` deliberately leaves it unsealed) adding UnitTestEx-specific configuration as a single, discoverable extension point rather than an ever-growing `RunAsync` parameter list - and registers a `WireMockRequestResponseLogger` against it that logs every genuine stubbed request/response pair (not the admin API calls used to configure mappings) through the self-hosted resource's own console output - captured/drained the same way as any other resource log entry - giving parity with Tier 1's `MockHttpClientHandler` request/response logging; defaults to `LogLevel.Information` (configurable via `AspireWireMockServerSettings.RequestResponseLogLevel`, read live so it may be set from within the caller-supplied server factory itself, or `LogLevel.None` to disable).
- *Enhancement:* Extended `TesterBase`/`AspireTesterBase.Delay` to accept an optional `reason` and to write any log messages captured since the last `Checkpoint()`/`Delay()` call to the test output (staying silent when there is nothing new to report). Added a new `Checkpoint(string reason)` method that provides the same reporting/log-flushing behavior without pausing.
- *Enhancement:* Added `ExpectLogNotContains` expectation (mirroring the existing `ExpectLogContains`) to confirm that the log output does **not** contain the specified text.
- *Enhancement:* `MockHttpClientFactory`/`MockHttpClientHandler`'s request/response logging level is now configurable via the new `MockHttpClientFactory.LogLevel` property (or fluent `UseLogLevel(LogLevel)`); defaults to `LogLevel.Debug`, unchanged from prior behavior. Set to `LogLevel.None` to disable this logging entirely.
 
## v5.11.1
- *Fixed:* Wrapped `Assembly.LoadFrom` in `TestSetUp` with try-catch to log exceptions and prevent setup failures.

## v5.11.0
- *Enhancement:* Added `AssertorBase.LogMessages` to enable access to the logs captured during execution of the test for assertion purposes. This is intended to be used in conjunction with the existing `ExpectLogContains` expectation to enable additional (more advanced) assertions against the logs.

## v5.10.0
- *Enhancement:* `TestSharedState` updated to enable request-based (isolated) state; with the corresponding `GetHttpRequestId()` method now made public.
- *Enhancement:* Added `ApiTesterBase.AddPreRunAction()`, `AddPostRunBeforeExpectationsAction()`, `AddPostRunAfterExpectationsAction()` and `AddPostRunAction()` to enable the addition of actions to be executed at different stages of the `Run`/`RunAsync` process for every underlying test. This will enable the addition of common pre/post processing logic without having to explicitly add to each test.
- *Enhancement:* `TEntryPoint` methods can now be specified as `static`.  
- *Enhancement:* `ApiError` added implicit conversion from (`string?`, `string`) tuple to enable simplified usage; e.g. `AssertErrors(("field", "Bad Request"))` versus `AssertErrors(new ApiError("field", "Bad Request"))`.
- *Fixed:* Reset `MockHttpClientRequest` internal state when using any `With*` method to ensure correct behavior.

## v5.9.2
- *Fixed:* The `MockHttpClientRequest` now resets the internal count state when overriding a response to ensure `Verify()` functions correctly.

## v5.9.1
- *Fixed:* The `MockHttpClientRequest` now caches the response content internally, and creates a new `HttpContent` instance for each request to ensure that the content can be read multiple times across multiple requests (where applicable); avoids potential object disposed error.
- *Fixed:* The `MockHttpClient.Reset()` was incorrectly resetting the `MockHttpClient` instance to its default state, but was not resetting the internal request configuration which is used to determine the response. This has now been corrected to reset the internal mocked state only.
- *Fixed:* The `ApiTesterBase` has had `UseSolutionRelativeContentRoot` added to correct the error where the underlying `WebApplicationFactory` was not correctly finding the `appsettings.json` file from the originating solution.

## v5.9.0
- *Enhancement:* Added `WithGenericTester` (_MSTest_ and _NUnit_ only) class to enable class-level generic tester usage versus one-off.
- *Enhancement:* Added `TesterBase.UseScopedTypeSetUp()` to enable a function that will be executed directly before each `ScopedTypeTester{TService}` is instantiated to allow standardized/common set up to occur.

## v5.8.0
- *Enhancement:* Extended the `MockHttpClientResponse.With*` methods to support optional _media type_ parameter to enable specification of the `Content-Type` header value.
- *Enhancement:* Added `HttpResponseMessageAssertor.AssertContentTypeProblemJson` to enable asserting that the content type is `application/problem+json`.
- *Fixed:* `HttpResponseMessageAssertor<TValue>.Value` no longer asserts the content type as `application/json` by default as this could not be overridden; this should be asserted explicitly using `AssertContentType()`, `AssertContentTypeJson()`, `AssertContentTypeProblemJson`, etc.

## v5.7.0
- *Enhancement:* Added `.NET10.0` support to all `UnitTestEx` packages.
- *Enhancement:* Added `AssertNoNamedHeader` to the `HttpResponseMessageAssertor` to enable asserting that a named header is not present in the response.

## v5.6.3
- *Fixed:* `TestSetUp` fixed to load _all_ assemblies on start up (versus selective) to ensure all `OneOffTestSetUpAttribute` implementations are executed prior to any test executions.
- *Fixed:* Added `IJsonSerializer.Clone()` and `JsonElementComparerOptions.Clone` to ensure cross test contamination does not occur.

## v5.6.2
- *Fixed:* Republish packages with a new version; last publish was incomplete.

## v5.6.1
- *Fixed:* The `ValueExpectations` corrected to ensure that the expected value is correctly compared against the actual value.

## v5.6.0
- *Enhancement:* The `RunAsync` methods updated to support `ValueTask` as well as `Task` for the `TypeTester` and `GenericTester` (.NET 9+ only).
- *Enhancement:* Added `HttpResultAssertor` for ASP.NET Minimal APIs `Results` (e.g. `Results.Ok()`, `Results.NotFound()`, etc.) to enable assertions via the `ToHttpResponseMessageAssertor`.
- *Enhancement:* `TesterBase<TSelf>` updated to support keyed services.
- *Enhancement* `ScopedTypeTester` created to support pre-instantiated scoped service where multiple tests can be run against the same scoped instance. The existing `TypeTester` will continue to directly execute a one-off scoped instance. These now exist on the `TesterBase<TSelf>` enabling broader usage.
- *Enhancement:* Added `TesterBase<TSelf>.Delay` method to enable delays to be added in a test where needed.
- *Fixed:* The `ExpectationsArranger` updated to `Clear` versus `Reset` after an assertion run to ensure no cross-test contamination.

## v5.5.0
- *Enhancement:* The `GenericTester` where using `.NET8.0` and above will leverage the new `IHostApplicationBuilder` versus existing `IHostBuilder` (see Microsoft [documentation](https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host) and [recommendation](https://github.com/dotnet/runtime/discussions/81090#discussioncomment-4784551)). Additionally, if a `TEntryPoint` is specified with a method signature of `public void ConfigureApplication(IHostApplicationBuilder builder)` then this will be automatically invoked during host instantiation. This is a non-breaking change as largely internal.

## v5.4.6
- *Fixed:* Added `TestFrameworkImplementor.SetLocalCreateFactory` to Xunit `ApiTestFixture` constructor to ensure set correctly for the `OnConfiguration` method override.

## v5.4.5
- *Fixed:* Added `TesterBase.JsonMediaTypeNames` which provides a list of valid JSON media types to be used to determine JSON-related payloads in tests.
- *Fixed:* Added Xunit `ApiTestFixture.OnConfiguration` to enable configuration to be perform prior to test execution.

## v5.4.4
- *Fixed:* The `XunitLocalTestImplementor.SetLocalImplementor` has been made public.
- *Fixed:* Added `TesterBase.ReplaceTestFrameworkImplementor` to enable dynamic replacement.

## v5.4.3
- *Fixed:* The `ValueAssertor.Result` is being obsoleted and replaced with `ValueAssertor.Value` to be more explicit. The `Result` property will be removed in a future version.
- *Fixed:* The `ValueAssertor` JSON-based assertions updated to serialize the `Value` and compare; versus, serializing the JSON and then comparing.
- *Fixed:* The `ObjectComparer.JsonAssert` is being obsoleted and replaced with `ObjectComparer.AssertJson` to be more consistent. The `JsonAssert` method will be removed in a future version.

## v5.4.2
- *Fixed:* The `HttpResponseMessageAssertorBase.AssertErrors` has been extended to check for both `IDictionary<string, string[]>` (previous) and `HttpValidationProblemDetails` (new) HTTP response JSON content.
- *Fixed:* The `HttpResponseMessageAssertorBase.AssertJson` corrected to not validate the content type as this should be handled by the `AssertContentType` method. The `AssertJson` method now only checks the content against the expected JSON value.

## v5.4.1
- *Fixed:* The `ToHttpResponseMessageAssertor` supports a new `HttpRequest` parameter to enable access to the originating `HttpContext` such that its `HttpResponse` is used; versus, creating new internally.

## v5.4.0
- *Enhancement:* All `CreateHttpRequest` and related methods moved to `TesterBase` to ensure availability for all derived testers.
- *Enhancement:* Added `ToHttpResponseMessageAssertor` to `ActionResultAssertor` and `ValueAssertor` that converts an `IActionResult` to an `HttpResponseMessage` and returns an `HttpResponseMessageAssertor` for further assertions. The underlying `Host` must be configured (DI) correctly for this to function; otherwise, an exception will be thrown.
- *Enhancement:* Added `WithApiTester` base class per test framework to provide a shared `ApiTester` instance per test class; versus instantiating per test method. Be aware that using may result in cross-test contamination.

## v5.3.0
- *Enhancement:* Added `MockHttpClientResponse.Header` methods to enable the specification of headers to be included in the mocked response.
  - The `MockHttpClient.WithRequestsFromResource` YAML/JSON updated to also support the specification of response headers.   

## v5.2.0
- *Enhancement:* Added `TesterBase<TSelf>.UseAdditionalConfiguration` method to enable additional configuration to be specified that overrides the `IHostBuilder` as the host is being built. This leverages the underlying `IConfigurationBuilder.AddInMemoryCollection` capability to add. This is intended to support additional configuration that is not part of the standard `appsettings.json` or `appsettings.unittest.json` configuration.

## v5.1.0
- *Enhancement:* Where an `HttpRequest` is used for an Azure Functions `HttpTriggerTester` the passed `HttpRequest.PathAndQuery` is checked against that defined by the corresponding `HttpTriggerAttribute.Route` and will result in an error where different. The `HttpTrigger.WithRouteChecK` and `WithNoRouteCheck` methods control the path and query checking as needed.

## v5.0.0
- *Enhancement:* `UnitTestEx` package updated to include only standard .NET core capabilities; new packages created to house specific as follows:
  - `UnitTestEx.Azure.Functions` created to house Azure Functions specific capabilities;
  - `UnitTestEx.Azure.ServiceBus` created to house Azure Service Bus specific capabilities;
  - This allows for more focused testing capabilities and provides a common pattern for ongoing extensibility; whilst also looking to limit cross package dependency challenges.
  - Existing usage will require references to the new packages as required. There should be limited need to update existing tests to use beyond the requirement for the root `UnitTestEx` namespace. The updated default within `UnitTestEx` is to expose the key capabilities from the root namespace. For example, `using UnitTestEx.NUnit`, should be replaced with `using UnitTestEx`.
- *Enhancement:* Updated `UnitTestEx.Xunit` to align with `UnitTestEx.NUnit` and `UnitTestEx.MSTest` for consistency; the following `UnitTestBase` methods have been removed and should be replaced with:
  - `CreateMockHttpClientFactory()` replaced with `MockHttpClientFactory.Create()`;
  - `CreateGenericTester()` replaced with `GenericTester.Create()`;
  - `CreateApiTester<TStartup>()` replaced with `ApiTester.Create<TStartup>()`;
  - `CreateFunctionTester<TStartup>()` replaced with `FunctionTester.Create<TStartup>()`.

## v4.4.2
- *Fixed*: Updated `System.Text.Json` package dependency to latest; resolve [Microsoft Security Advisory CVE-2024-43485](https://github.com/advisories/GHSA-8g4q-xg66-9fp4).

## v4.4.1
- *Fixed:* Updated all package dependencies to latest.

## v4.4.0
- *Enhancement:* Added `ExpectJson` and `ExpectJsonFromResource` to `IValueExpectations` to enable value comparison against the specified (expected) JSON.

## v4.3.2
- *Fixed*: Added `TraceRequestComparisons` support to `MockHttpClient` to enable tracing for all requests.

## v4.3.1
- *Fixed*: Added `StringSyntaxAttribute` support to improve intellisense for JSON and URI specification.

## v4.3.0
- *Enhancement:* A new `MockHttpClient.WithRequestsFromResource` method enables the specification of the Request/Response configuration from a YAML/JSON embedded resource. The [`mock.unittestex.json`](./src/UnitTestEx/Schema/mock.unittestex.json) JSON schema defines content.

## v4.2.0
- *Enhancement:* Any configuration specified as part of registering the `HttpClient` services from a Dependency Injection (DI) perspective is ignored by default when creating an `HttpClient` using the `MockHttpClientFactory`. This default behavior is intended to potentially minimize any side-effect behavior that may occur that is not intended for the unit testing. See [`README`](./README.md#http-client-configurations) for more details on capabilities introduced; highlights are:
  - New `MockHttpClient.WithConfigurations` method indicates that the `HttpMessageHandler` and `HttpClient` configurations are to be used.
  - New `MockHttpClient.WithoutMocking` method indicates that the underlying `HttpClient` is **not** to be mocked; i.e. will result in an actual/real HTTP request to the specified endpoint. This will allow the mixing of real and mocked HTTP requests within the same test.

## v4.1.2
- *Fixed*: The `AssertLocationHeader` has been corrected to also support the specification of the `Uri` as a string. Additionally, contains support has been added with `AssertLocationHeaderContains`.

## v4.1.1
- *Fixed:* The `TypeTester` was not correctly capturing and outputting any of the logging, and also (as a result) the `ExpectLogContains` was not functioning as expected.

## v4.1.0
- *Enhancement:* Removed the `FunctionsStartup` constraint for `TEntryPoint` to enable more generic usage.
- *Enhancement:* Enable `Microsoft.Azure.Functions.Worker.HttpTriggerAttribute` (new [_isolated_](https://learn.microsoft.com/en-us/azure/azure-functions/dotnet-isolated-process-guide) function support), in addition to existing `Microsoft.Azure.WebJobs.HttpTriggerAttribute` (existing [_in-process_](https://learn.microsoft.com/en-us/azure/azure-functions/functions-dotnet-class-library) function support), within `HttpTriggerTester`.
- *Enhancement:* Enable `Microsoft.Azure.Functions.Worker.ServiceBusTriggerAttribute` (new [_isolated_](https://learn.microsoft.com/en-us/azure/azure-functions/dotnet-isolated-process-guide) function support), in addition to existing `Microsoft.Azure.WebJobs.ServiceBusTriggerAttribute` (existing [_in-process_](https://learn.microsoft.com/en-us/azure/azure-functions/functions-dotnet-class-library) function support), within `ServiceBusTriggerTester`.
  - Additionally, `CreateServiceBusMessageActions` is being renamed to `CreateWebJobsServiceBusMessageActions`; a new `CreateWorkerServiceBusMessageActions` has been introduced to support _isolated_ `Microsoft.Azure.Functions.Worker.ServiceBusTriggerAttribute` testing.
- *Enhancement*: Upgraded `NUnit` dependency to `4.0.1`; all unit tests now leverage the `NUnit` constraint model testing approach.
  - **Note**: Also, as a result it is recommended prior to upgrading to `v4.1.0`, where using `NUnit`, that all existing unit tests are updated to use the new constraint model testing approach; see [migration guide](https://docs.nunit.org/articles/nunit/release-notes/Nunit4.0-MigrationGuide.html) for details.

## v4.0.1
- *Fixed:* The `FunctionTesterBase` was updated to correctly load the configuration in the order similar to that performed by the Azure Functions runtime fabric.
- *Fixed:* Removed all dependencies to `Newtonsoft.Json`; a developer will need to explicitly add this dependency and `IJsonSerializer` implementation where applicable.

## v4.0.0
All internal dependencies to `CoreEx` have been removed. This is intended to further generalize the capabilities of `UnitTestEx`; but more importantly, break the circular dependency reference between the two repositories. New `CoreEx.UnitTesting*` packages have been created to extend the `UnitTestEx` capabilities for `CoreEx`.
 - *Enhancement:* All typed value assertions have been named `AssertValue` for consistency; otherwise, `AssertContent` for a simple string comparison.
 - *Enhancement:* All JSON-related assertions have been named `AssertJson*` for consistency.
 - *Enhancement:* The `CreateServiceBusMessage` methods that accept a generic `T` value have been renamed to `CreateServiceBusMessageFromValue`.
 - *Enhancement:* The `Expectations` capabilities have been greatly improved to support new expectations to be added/extended.
 - *Enhancement:* A new `GenericTester` that explicitly supports a `TValue` has been added; use new `GenericTester.CreateFor<TValue>` to instantiate/use.
 - *Enhancement:* Removed `KellermanSoftware.CompareNetObjects` dependency; all comparisons use internal `JsonElementComparer` which has proper/improved support for fully qualified paths, including optional array indexers. The related `JsonElementComparerOptions` provides a means to control the comparison behaviour. 
 - *Enhancement:* The `ObjectComparer` has been reinstated and now leverages the `JsonElementComparer` internally.
 - *Enhancement:* Updated to only support `.NET6.0` and above; added `.NET8.0` support.

The enhancements have been made in a manner to maximize backwards compatibility with previous versions of `UnitTestEx` where possible; however, some breaking changes were unfortunately unavoidable (and made to improve overall). There may be an opportunity for the consuming developer to add extension methods to support the previous naming conventions if desired; note that the next `CoreEx` version (`v3.6.0`) will implement extensions in new `CoreEx.UnitTesting` packages to support existing behaviors (where applicable).

## v3.1.0
- *Enhancement:* Updated all package dependencies to latest.
- *Enhancement:* The `GenericTester` updated to support `IHostStartup` to enable shared host dependency injection configuration.
- *Enhancement:* Added `IEventExpectations<TSelf>` and `ILoggerExpectations<TSelf>` support to `GenericTester` and `ValidationTester`.
- *Enhancement:* Moved the `CreateServiceBusMessage` and related methods from `FunctionTesterBase` up the inheritance hierarchy to `TesterBase<TSelf>` to enable broader usage.
- *Enhancement:* Added `ExpectEventFromJsonResource` and `ExpectDestinationEventFromJsonResource` expectations to simplify specification versus having to instantiate `EventData`.
- *Enhancement:* The `JsonElementComparer` now defaults to case-insensitive comparison.
- *Enhancement:* All internal usage of the `ObjectComparer` replaced with usage of the `JsonElementComparer` to break external dependency. All `MembersToIgnore` have been replaced with `PathsToIgnore` (being the fully-qualified JSON path) as this is more explicit and less error prone. The `ObjectComparer` has been flagged as `Obsolete` and will be removed in a later version.

## v3.0.0
- *Enhancement:* Updated `CoreEx` dependencies to `3.0.0` as breaking changes were introduced. There are no breaking changes within `UnitTestEx` as a result; primarily related to the key `CoreEx` dependency.
  - Given the `CoreEx` dependency, explicitly the creation of the new `CoreEx.AspNetCore`, this `UnitTextEx` version is not backwards compatible with previous versions of `CoreEx` (i.e. `2.x.x`).
- *Enhancement:* Updated all package dependencies to latest.
- *Fixed:* Corrected the log output to ensure they appear in sequence logged.

## v2.2.3
- *Fixed:* The `ServiceBusMessageActionsAssertor` logging now logs regardless of whether it is the last parameter in the method being executed.
- *Fixed:* The loading of the `appsettings.unittest.json` has been moved after the `FunctionsStartup.ConfigureAppConfiguration` to override correctly.

## v2.2.2
- *Fixed:* Extended the `FunctionTesterBase` to enable `CreateServiceBusMessageActions` and `CreateServiceBusSessionMessageActions` similar to	`CreateServiceBusMessage` to enable mocked, unit testable, assert enabled, actions.

## v2.2.1
- *Fixed:* The `MockHttpClientRequest` request Uri validation fixed.

## v2.2.0
- *Fixed:* The `MockHttpClientRequest` request validation predicate has been improved to handle URL encoding.
- *Enhancement:* The `FunctionTesterBase` has been extended to support the creation of a `ServiceBusReceivedMessage` using  `CreateServiceBusMessage(EventData)`, `CreateServiceBusMessage(ServiceBusMessage)` and `CreateServiceBusMessage(AmqpAnnotatedMessage)`.
- *Enhancement:* Added `ExpectLogContains` expectation to confirm that the log output contains the specified text.
- *Enhancement:* Updated all package dependencies to latest.
- *Enhancement:* Added `.NET7.0` support to all `UnitTestEx` packages.

## v2.1.3
- *Fixed:* The `EventExpectations` internally assigned [members to ignore](https://github.com/GregFinzer/Compare-Net-Objects/wiki/Ignoring-Members) updated to use `ClassName.MemberName` syntax to explicitly ignore.
- *Fixed:* Added `ExpectEventValue` and `ExpectDestinationEventValue` expectations to simplify specification versus having to instantiate `EventData` with expected `Value`.
- *Fixed:* To remove any `EventData.Value` implementation (`Type`) differences the `EventData` is now serialized during runtime publish, then deserialized prior to expectation check within test.

## v2.1.2
- *Issue [52](https://github.com/Avanade/UnitTestEx/issues/52):* `UnitTestBase.TestServer` is now `public` (versus previous `protected`).
- *Issue [51](https://github.com/Avanade/UnitTestEx/issues/51):* Anonymous types create read-only properties; these were by default ignored when comparing. Read-only properties are now included by default within the `ObjectComparer`; note that these defaults can be overridden where applicable.

## v2.1.1
- *Fixed:* Incorrect package deployment; corrected.

## v2.1.0
- *Enhancement:* Added `TestSetUp.RegisterAutoSetUp` that will automatically throw a `TestSetUpException` where unsuccessful; otherwise, queues the successful output message. This is required as most testing frameworks do not allow for a log write during construction or fixture set up. The underlying _UnitTestEx_ test classes will automatically log write where entries are discovered in the queue. This will at least ensure one of the underlying tests will output the success output where applicable. Otherwise, to log write explicitly use `TestSetUp.LogAutoSetUpOutputs`.

## v2.0.0
- *Enhancement:* Updated `CoreEx` dependencies to `2.0.0` as breaking changes were introduced. There are no breaking changes within `UnitTestEx` as a result; primarily related to the key `CoreEx` dependency.

## v1.0.27
- *Enhancement:* `TestSetUp` cloned (from `TestSetUp.Default`) per `TesterBase` instance to allow specific test changes.
- *Enhancement:* `EventExpectations` now supports `HasEvents` which simply verifies that one or more events were sent (ignores contents). 
- *Enhancement:* `ValidationTester` extended to support `RunCode` methods that execute passed action/function then catch and validate any thrown `ValidationException`.
- *Enhancement:* Added user identifier (`object`) support for `UseUser` and `WithUser` that leverages the `TestSetUp.UserNameConverter`.
- *Enhancement:* Underlying host created within the context of a `lock` to ensure thread-safety. Protections now in place to prohibit further changes once host has been created (`ResetHost` added to explicitly enable further changes if/when needed).
- *Enhancement* `HttpTesterBase` supports multi-threaded logging leveraging the new `unit-test-ex-request-id` header to coordinate between test and api.

## v1.0.26
- *Enhancement:* Moved `username` from all constructors to `UseUser(userName)` method. Additional, `WithUser(userName)` added to `ApiTester` to override the user name for a specific test invocation.
- *Enhancement:* All references to `Username` renamed to `UserName` for consistency with the .NET framework naming convention.
- *Enhancement:* Added `UsingApiTester` to provide a shared `ApiTester` instance per test class; versus instantiating per test method. Be aware that using may result in cross-test contamination.
- *Enhancement:* The `ILogger` test instances updated to use `TestSharedState` as a means to pass between hosted process and test process. Be aware that when tests are executed asynchronously there is currently no guarantee that the logs will be attributed to the correct test.
- *Enhancement:* Added `TestSetUp.Environment` to specify the .NET environment for the likes of configuration file loading; defaults to `Development`.
- *Enhancement:* The mocked `Response.RequestMessage` property is now updated with the initiating request.
- *Enhancement:* Support for mocked default (unnamed) `HttpClient` added via `MockHttpClientFactory.CreateDefaultClient` method.

## v1.0.25
- *Fixed:* Renamed `Expect` extensions methods to match convention consistently.
- *Enhancement:* Added `SystemExtensionMethods` class to enable the likes of `int.ToGuid()` for setting test-oriented `Guid` values.
- *Fixed:* `ApiTester` updated such that `appsettings.unittest.json` is optional.
- *Enhancement:* Added `ValidationTester` to support testing of an `IValidator` directly.
- *Enhancement:* Added `GenericTester` to support testing of any generic code directly.
- *Fixed:* Handle `AggregateException` by using its `InnerException` as the `Exception`.

## v1.0.24
- *Enhancement:* Updated the `ControllerTester` removing the HTTP request capabilities and moving into new `HttpTester`; this creates a more logical split as the latter needs no knowledge of the `Controller`. This new tester is available via `ApiTester.Http().Run(...)`.
- *Enhancement:* Added new `UnitTextEx.Expectations` namespace; when added will enable `Expect*` and `Ignore*` pre-execution assertions, that are then executed post `Run`/`RunAsync`. Some testers now also support the specification of a `TResponse` generic `Type` to enable further response value-related expectations.

## v1.0.23
- *Fixed:* The mock verification was not correctly updating the counter where there was a timeout. This has been corrected.

## v1.0.22
- *Enhancement:* Update `CoreEx` dependencies to `1.0.4`.
- *Fixed:* Updated the Mock verification code and customized implementation to improve checking and error message.

## v1.0.21
- *Enhancement:* Update `CoreEx` dependencies to `1.0.3`.
- *Enhancement:* Improve precision of milliseconds logging.

## v1.0.20
- *Fixed:* Expression invocation was incorrectly being invoked twice (and within the same scope), one with an await and the other without, racing each other and referencing the same DI scoped instances. 

## v1.0.19
- *Fixed:* Added extra validation to test methods that accept expressions to ensure only simple expressions (no method-chaining) are allowed. There are other non-expression methods that should be used to enable these more advanced scenarios. In doing so however, some validation and logging features may not work as well as the expression enabled functionalities.
- *Fixed:* Where using `MockHttpClientResponse.Delay` this was performing a `Thread.Sleep` internally which ignored the usage of the `CancellationToken` passed into the `SendAsync`. The `Thread.Sleep` has been replaced with a `Task.Delay` which is now passed the `CancellationToken` from the caller. This has also been extended where using `WithSequence`.

## v1.0.18
- *Fixed:* Prior change for `ApiTester` related to `appsettings.unittest.json` was not loading early enough and therefore not available for `startup` configuration activities. This has now been resolved by pre-reading and adding as in-process environment variables.
- *Enhancement:* Added `TypeTester` support to `ApiTester`.
- *Enhancement:* `TypeTester` updated to `Run` _synchronous_ methods as well as asynchronous.
- *[Issue 30](https://github.com/Avanade/UnitTestEx/issues/30)*: Added support to specify the default JSON serializer via `appsettings.unittest.json`. The following JSON will set the `CoreEx.Json.JsonSerializer.Default` to use `CoreEx.Newtonsoft.Json.JsonSerializer` versus the default `CoreEx.Text.Json.JsonSerializer`: `{ "DefaultJsonSerializer": "Newtonsoft.Json" }`.

## v1.0.17
- *Fixed:* `ApiTester` was not finding the `appsettings.json` from originating solution. Updated the content root explicitly with the current directory: `UseSolutionRelativeContentRoot(Environment.CurrentDirectory)`.
- *Enhancement:* Added support for finding `appsettings.unittest.json` file, always added last to override any other previous settings (including environment variables, etc.).
- *Fixed:* `MockHttpClientRequest` was incorrectly comparing the URL with an unencoded version; will always compare the original URL which must match on encodings also.

## v1.0.16
- *Enhancement:* Added additional `FunctionTesterBase.CreateHttpRequest` overloads to specify the `Content-Type`; defaults to `MediaTypeNames.Text.Plain`.
- *Enhancement:* **Breaking change.** Renamed `ControllerTester.RunWithRequest` to `RunHttpRequest` to be more aligned to `FunctionTesterBase`. Also updated to support same set of overloads for consistency.
- *Enhancement:* Improved the test logging such that the pre-execution details, such as HTTP request content, is output prior to execution to aid debugging of any exceptions/failures. 

## v1.0.15
- *Enhancement:* Added `ActionResultAssertor.GetValue` and `AssertJson` to be consistent with `HttpResponseMessageAssertor`.
- *Enhancement:* Added `AssertLocationHeader` and `AssertETagHeader` to both `HttpResponseMessageAssertor` and `ActionResultAssertor` (for `ValueContentResult`).
- *Enhancement:* Updated `JsonElementComparer` to return/list the differences found. Also, supports `PathsToIgnore` functionality.
- *Enhancement:* Added `MockHttpClientRequest.TraceRequestComparisons` that indicates whether the request content comparison differences should be trace logged to aid in debugging/troubleshooting.

## v1.0.14
- *Enhancement:* Added body value parameter to the `ControllerTester` to allow where not directly specified for the underlying run method.
- *Enhancement:* Added `HttpRequestOptions` parameter to the `ControllerTester` to allow further control and configuration of the `Uri` for the `Run` methods.
- *Enhancement:* Added some additional HTTP status code assertors.
- *Enhancement:* `HttpResponseMessageAssertor.AssertJson` added to support JSON comparisons where no `Type` is known.
- *Enhancement:* `HttpResponseMessageAssertor.GetValue<TCollResult, TColl, TItem>` added to support `ICollectionResult` responses.

## v1.0.13
- *[Issue 27](https://github.com/Avanade/UnitTestEx/issues/27)*: The `TypeTester` has been updated to ensure the result is logged correctly regardless of underlying `Type`.
- *[Issue 28](https://github.com/Avanade/UnitTestEx/issues/28)*: The `FunctionTester` has been updated to be more resilient to the JSON within `local.settings.json`; i.e. ignore comments and trailing commas.
- *Enhancement:* `ApiTester` and `FunctionTester` updated to provide a `GetLogger<TCategoryName>` method to simplify access to a typed logger.

## v1.0.12
- *Enhancement:* **Breaking change.** Integrate [`CoreEx`](https://github.com/Avanade/CoreEx/) package which primarily brings [`IJsonSerializer`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx/Json/IJsonSerializer.cs) functionality to enable configuration of either [`CoreEx.Text.Json.JsonSerializer`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx/Text/Json/JsonSerializer.cs) (default) or [`CoreEx.Newtonsoft.Json.JsonSerializer`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.Newtonsoft/Json/JsonSerializer.cs). The `MockHttpClientFactory`, `ApiTester` and `FunctionTester` have new method `UseJsonSerializer` to individually update from the default. To change the default for all tests then set [`CoreEx.Json.JsonSerializer.Default`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx/Json/JsonSerializer.cs) to the desired serializer.
- *Enhancement:* Improved the replacement of the `MockHttpClientFactory` with the `ApiTester` and `FunctionTester`. Existing code `test.ConfigureServices(sc => mcf.Replace(sc))` can be replaced with `test.ReplaceHttpClientFactory(mcf)`.
- *Enhancement:* Added `ReplaceSingleton`, `ReplaceScoped` and `ReplaceTransient` methods directly to `ApiTester` and `FunctionTester`. For example, existing code `test.ConfigureServices(sc => sc.ReplaceTransient<XXX>())` can be replaced with `test.ReplaceTransient<XXX>()`.
- *Enhancement:* Added additional `CreateHttpRequest` overloads to support additional parameters `HttpRequestOptions? requestOptions = null, params IHttpArg[] args` as enabled by `CoreEx`. These enable additional capabilities for the `HttpRequest` query string and headers.

## v1.0.11
- *[Issue 24](https://github.com/Avanade/UnitTestEx/issues/24)*: Added additional `IServiceCollection.Replace` extension methods to support `ReplaceXxx<T>()` and `ReplaceXxx<T, T>()` to match the standard `AddXxx` methods.

## v1.0.10
- *[Issue 22](https://github.com/Avanade/UnitTestEx/issues/22)*: `TypeTester.Run` and `RunAsync` methods updated to support `Func` versus `Expression<Func>` to simplify runtime usage.

## v1.0.9
- *[Issue 20](https://github.com/Avanade/UnitTestEx/issues/20)*: Enabled casting of a `ResultAssertor` to an `ActionResultAssertor` where the result `Type` is `IActionResult` via the `ResultAssertor.ToActionResultAssertor` method.
- *Enhancement:* Enabled casting of a `ResultAssertor` to an `HttpResponseMessageAssertor` where the result `Type` is `HttpResponseMessage` via the `ResultAssertor.HttpResponseMessageAssertor` method.

## v1.0.8
- *[Issue 18](https://github.com/Avanade/UnitTestEx/issues/18)*: `ActionResultAssertor.Assert` with object value was not performing correct comparison when result is `ContentResult` and the underlying `ContentType` was `Json`.
- *Enhancement:* Write the `Contents` to the test output where the result is `ContentResult`.

## v1.0.7
- *[Issue 12](https://github.com/Avanade/UnitTestEx/issues/12)*: `ObjectComparer.Assert` added for each test framework that compares two objects and will fail, and report, where there is not a match.
- *[Issue 14](https://github.com/Avanade/UnitTestEx/issues/14)*: Re-introduced [`ServiceBusTriggerTester`](./src/UnitTestEx/Functions/ServiceBusTriggerTester.cs) which manages execution and automatically logs the value associated with the trigger.
- *[Issue 14](https://github.com/Avanade/UnitTestEx/issues/14)*: The `ServiceBusTriggerTester.Emulate` ([`ServiceBusEmulatorTester`](./src/UnitTestEx/Functions/ServiceBusEmulatorTester.cs)) manages the execution of the `ServiceBusTriggerAttribue` function method by orchestrating Azure Service Bus integration in a similar manner as if the Azure function run-time proper had invoked.
- *[PR 16](https://github.com/Avanade/UnitTestEx/pull/16)*: Support all media types in `MockHttpClientRequest`.
- *Enhancement:* All `Run` methods now support a `RunAsync` where appropriate.

## v1.0.6
- *[Issue 10](https://github.com/Avanade/UnitTestEx/issues/10)*: **Breaking change.** Changed the `ActionResultAssertor.AssertAccepted` and `ActionResultAssertor.AssertCreated` to assert status only; the existing value check should be performed using the `ActionResultAssertor.Assert`. Pattern now is to check status and value separately (no longer all inclusive).
- *[Issue 10](https://github.com/Avanade/UnitTestEx/issues/10)*:  **Breaking change.** Changed the `HttpResponseMessageAssertor.AssertAccepted` and `HttpResponseMessageAssertor.AssertCreated` to assert status only; the existing value check should be performed using the `ActionResultAssertor.Assert`. Pattern now is to check status and value separately (no longer all inclusive).
- *[Issue 10](https://github.com/Avanade/UnitTestEx/issues/10)*:  **Breaking change.** Changed `ActionResultAssertor.AssertBadRequest` and `HttpResponseMessageAssertor.AssertBadRequest` to assert status only; added new `AssertErrors` to each for error message asserting.
- *[Issue 9](https://github.com/Avanade/UnitTestEx/issues/9)*:  Add `Services` property (`IServicesCollection`) to both `ApiTesterBase` and `FunctionTesterBase`. This allows direct access to the underlying `Services` outside of the more typical `Run`.

## v1.0.5
- *[Issue 7](https://github.com/Avanade/UnitTestEx/issues/7)*: Added delay (sleep) option so response is not always immediate.
- *Enhancement:* **Breaking change.** `Functions.GenericTriggerTester` replaced with `Hosting.TypeTester` as agnostic to any function trigger. `Functions.TriggerTesterBase` replaced with `Hosting.HostTesterBase` for same agnostic reasoning. `FunctionTestBase.GenericTrigger` method renamed to `FunctionTestBase.Type` so as to not imply a _trigger_ requirement (i.e. can be any _Type+Method_ that needs testing).

## v1.0.4
- *[Issue 3](https://github.com/Avanade/UnitTestEx/issues/3)*: Added support for MOQ `Times` struct to verify the number of times a request is made.
- *[Issue 4](https://github.com/Avanade/UnitTestEx/issues/4)*: Added support for MOQ sequences; i.e. multiple different responses.
- *[Issue 5](https://github.com/Avanade/UnitTestEx/issues/5)*: Delete `MockServiceBus` as the mocking failed to work as intended. This has been replaced by `FunctionTesterBase` methods of `CreateServiceBusMessage`, `CreateServiceBusMessageFromResource` and `CreateServiceBusMessageFromJson`.

## v1.0.3
- *Fixed:* `MockHttpClientFactory.CreateClient` overloads were ambiguous, this has been corrected.
- *Fixed:* Resolved logging output challenges between the various test frameworks and `ApiTester` (specifically) to achieve consistent output.
- *Enhancement:* The logging output now includes scope details.
- *Added:* New `MockServiceBus.CreateReceivedMessage` which will mock the `ServiceBusReceivedMessage` and add the passed value as serialized JSON into the `Body` (`BinaryData`).

## v1.0.2
- *Added:* A new `GenericTestertrigger` has been enabled for non HTTP-triggered functions.
- *Added:* Assert capabilities, where applicable, support runtime `Exception` capturing, and have `AssertSuccess` and `AssertException` accordingly. There is a new `VoidAsserter` to ensure success or exception where a function is `void`.

## v1.0.1
- *New:* Initial publish to GitHub/NuGet.