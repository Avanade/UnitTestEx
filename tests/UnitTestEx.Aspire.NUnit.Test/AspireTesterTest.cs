using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Azure.Messaging.EventGrid;
using Moq;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using NUnit.Framework;
using UnitTestEx.Abstractions;
using UnitTestEx.Api.Models;

namespace UnitTestEx.Aspire.NUnit.Test
{
    [TestFixture]
    public class AspireTesterTest : WithAspireTester<Projects.UnitTestEx_Aspire_AppHost>
    {
        [Test]
        public void WithAspireTester_InvokesFixtureLifecycleHooks()
        {
            Assert.That(LifecycleCallbacks, Is.EqualTo(new[] { "before", "after" }));
        }

        [OneTimeSetUp]
        public async Task StartSharedAppHostAsync()
        {
            Test.WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue");
            await Test.WaitForResourceAsync("api");
        }

        [OneTimeTearDown]
        public async Task DisposeSharedAppHostAsync() => await DisposeAsync();

        [Test]
        public void Http_Get_ReturnsSuccess()
        {
            Test.Http("api")
                .Run(HttpMethod.Get, "Person?firstName=John&lastName=Doe")
                .AssertOK()
                .AssertContent("John-Doe-");
        }

        [Test]
        public void WithResourceEnvironment_AppliedBeforeBuild()
        {
            Test.Http("api")
                .Run(HttpMethod.Get, "Person/1")
                .AssertOK()
                .AssertValue(new Person { Id = 1, FirstName = "Bob", LastName = "Smith" });
        }

        [TestCase(null, false)]
        [TestCase("", false)]
        [TestCase("/subscriptions/test/topics/events", false)]
        [TestCase(null, true)]
        [TestCase("", true)]
        [TestCase("/subscriptions/test/topics/blobs", true)]
        public async Task FunctionsWebhook_PreservesTopicOrUsesDefault(string? topic, bool blobWebhook)
        {
            await Test.WaitForResourceAsync("mockhost");
            var eventGridEvent = new EventGridEvent("test-subject", "test-event", "1.0", BinaryData.FromObjectAsJson(new { value = "payload" }));
            if (topic is not null)
                eventGridEvent.Topic = topic;

            var route = blobWebhook ? "/runtime/webhooks/blobs" : "/runtime/webhooks/EventGrid";
            var stub = await Test.HttpMock("mockhost")
                .Request(HttpMethod.Post, route)
                .Times(Times.Once())
                .WithJsonBody(new[]
                {
                    new
                    {
                        id = eventGridEvent.Id,
                        topic = string.IsNullOrEmpty(topic) ? "UnitTestEx" : topic,
                        subject = eventGridEvent.Subject,
                        eventType = eventGridEvent.EventType,
                        eventTime = eventGridEvent.EventTime,
                        dataVersion = eventGridEvent.DataVersion,
                        metadataVersion = "1",
                        data = new { value = "payload" }
                    }
                })
                .Respond.WithAsync(HttpStatusCode.Accepted);

            using var response = blobWebhook
                ? await Test.FunctionsWebhook("mockhost").PostBlobCreatedAsync("Host.Functions.Test", eventGridEvent)
                : await Test.FunctionsWebhook("mockhost").PostEventGridAsync("Host.Functions.Test", [eventGridEvent]);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            await stub.VerifyAsync();
        }

        [Test]
        public async Task BeforeStart_InvokedInOrder_BeforeAnyResourceStarts()
        {
            var order = new System.Collections.Generic.List<string>();

            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .BeforeStart(app =>
                {
                    Assert.That(app, Is.Not.Null);
                    order.Add("first");
                    return Task.CompletedTask;
                })
                .BeforeStart(app =>
                {
                    Assert.That(app, Is.Not.Null);
                    order.Add("second");
                    return Task.CompletedTask;
                });

            // Triggers build+start; both BeforeStart callbacks must already have run (in registration order) before this returns.
            await tester.WaitForResourceAsync("api");

            Assert.That(order, Is.EqualTo(new[] { "first", "second" }));
        }

        [Test]
        public async Task BeforeStart_BlocksAppHostEntryPointStartUntilComplete()
        {
            string[] startedStates = [KnownResourceStates.Starting, KnownResourceStates.Waiting, KnownResourceStates.Running, KnownResourceStates.RuntimeUnhealthy, KnownResourceStates.FailedToStart, KnownResourceStates.Exited, KnownResourceStates.Finished];
            var violations = new System.Collections.Generic.List<string>();

            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .BeforeStart(async app =>
                {
                    // The AppHost's own entry point calls Run() on a separate thread as soon as Build() returns; give it ample time to (incorrectly) start resources.
                    await Task.Delay(TimeSpan.FromSeconds(10));

                    if (app.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.IsCancellationRequested)
                        violations.Add("host started");

                    foreach (var resource in app.Services.GetRequiredService<DistributedApplicationModel>().Resources)
                    {
                        if (app.ResourceNotifications.TryGetCurrentState(resource.Name, out var state) && state.Snapshot.State?.Text is string text && startedStates.Contains(text))
                            violations.Add($"{resource.Name}: {text}");
                    }
                });

            await tester.WaitForResourceAsync("api");

            Assert.That(violations, Is.Empty);
        }

        [Test]
        public async Task BeforeStart_Throws_AbortsStartUpAndPropagates()
        {
            DistributedApplication? application = null;
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .BeforeStart(app =>
                {
                    application = app;
                    throw new InvalidOperationException("Simulated pre-start failure.");
                });

            var ex = Assert.ThrowsAsync<InvalidOperationException>(() => tester.WaitForResourceAsync("api"));
            Assert.That(ex.Message, Is.EqualTo("Simulated pre-start failure."));
            Assert.That(application, Is.Not.Null);
            Assert.Throws<ObjectDisposedException>(() => application!.Services.GetRequiredService<IServiceScopeFactory>());
        }

        [Test]
        public async Task BeforeStart_CanResolveConnectionStringResource()
        {
            string? connectionString = null;

            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .BeforeStart(async app => connectionString = await AspireTesterBase.GetConnectionStringAsync(app, "test-db"));

            // Triggers build+start; GetConnectionStringAsync must have already resolved the value above - Aspire's own testing extension
            // of the same name would throw here as the application has not yet started (see AspireTesterBase.GetConnectionStringAsync's remarks).
            await tester.WaitForResourceAsync("api");

            Assert.That(connectionString, Is.EqualTo("Data Source=unit-test;"));
        }

        [Test]
        public async Task AfterStart_InvokedInOrder_AfterBeforeStartAndResourcesStarted()
        {
            var order = new System.Collections.Generic.List<string>();

            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .BeforeStart(app =>
                {
                    Assert.That(app, Is.Not.Null);
                    order.Add("before");
                    return Task.CompletedTask;
                })
                .AfterStart(app =>
                {
                    Assert.That(app, Is.Not.Null);
                    order.Add("first");
                    return Task.CompletedTask;
                })
                .AfterStart(app =>
                {
                    Assert.That(app, Is.Not.Null);
                    order.Add("second");
                    return Task.CompletedTask;
                });

            // Triggers build+start; BeforeStart, then both AfterStart callbacks (in registration order), must already have run before this returns.
            await tester.WaitForResourceAsync("api");

            Assert.That(order, Is.EqualTo(new[] { "before", "first", "second" }));
        }

        [TestCase("failure")]
        [TestCase("timeout")]
        [TestCase("cancellation")]
        public async Task AfterStart_Throws_AbortsStartUpAndPropagates(string kind)
        {
            DistributedApplication? application = null;
            var failure = new InvalidOperationException("Simulated post-start failure.");
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .AfterStart(async app =>
                {
                    application = app;
                    if (kind == "timeout")
                        await app.WaitForResourceAsync("never-ready", TimeSpan.FromMilliseconds(20));
                    if (kind == "cancellation")
                        throw new OperationCanceledException(new System.Threading.CancellationToken(true));
                    throw failure;
                });

            var ex = Assert.CatchAsync<Exception>(() => tester.WaitForResourceAsync("api"));
            if (kind == "timeout")
                Assert.That(ex, Is.TypeOf<TimeoutException>());
            else if (kind == "cancellation")
                Assert.That(ex, Is.InstanceOf<OperationCanceledException>());
            else
                Assert.That(ex, Is.SameAs(failure));
            Assert.That(application, Is.Not.Null);
            Assert.Throws<ObjectDisposedException>(() => application!.Services.GetRequiredService<IServiceScopeFactory>());
        }

        [Test]
        public async Task AfterStart_CanWaitForResourceHealthy_UsingExtensionMethod()
        {
            var waited = false;

            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .AfterStart(async app =>
                {
                    // Safe to call from within AfterStart as it operates directly against 'app', unlike the instance WaitForResourceAsync which would deadlock here.
                    await app.WaitForResourceAsync("api");
                    waited = true;
                });

            await tester.WaitForResourceAsync("api");

            Assert.That(waited, Is.True);
        }

        [Test]
        public async Task Checkpoint_And_Delay_AggregatesResourceLogs()
        {
            Test.ResetLogs();
            var originalImplementor = Test.Implementor;
            var spy = new SpyTestFrameworkImplementor(originalImplementor);
            Test.ReplaceTestFrameworkImplementor(spy);

            try
            {
                var checkpointResult = Test.Checkpoint("Confirming Checkpoint() writes context for Aspire multi-host testers too.");

                // Fire a raw (uninstrumented) request against the 'api' resource part-way through the delay window to simulate genuine background/inter-resource activity that is not
                // tied to a tester-driven request/response (which would otherwise claim - and so report - the resource's log line itself, rather than Delay).
                var backgroundCallTask = Task.Run(async () =>
                {
                    await Task.Delay(300);
                    using var client = ((IHttpClientSource)Test).CreateHttpClient("api");
                    using var response = await client.GetAsync("Person/1");
                    response.EnsureSuccessStatusCode();
                });

                var sw = Stopwatch.StartNew();
                var delayResult = Test.Delay(TimeSpan.FromSeconds(2), "Waiting for a background Person lookup to complete and log.");
                sw.Stop();

                await backgroundCallTask;

                Assert.That(checkpointResult, Is.SameAs(Test));
                Assert.That(delayResult, Is.SameAs(Test));
                Assert.That(sw.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(2) - TimeSpan.FromMilliseconds(200)), $"Expected to delay ~2s, actually waited {sw.Elapsed}.");
                Assert.That(spy.Lines, Does.Contain("CHECKPOINT >"));
                Assert.That(spy.Lines.Any(l => l != null && l.Contains("DELAY (00:00:02) >")), Is.True);
                Assert.That(spy.Lines.Any(l => l != null && l.Contains("Waiting for a background Person lookup to complete and log.")), Is.True);
                Assert.That(spy.Lines, Does.Contain("LOGGING >"));
                Assert.That(spy.Lines.Any(l => l != null && l.Contains("Get using identifier 1.") && l.EndsWith("(api)]", StringComparison.Ordinal)), Is.True);
            }
            finally
            {
                Test.ReplaceTestFrameworkImplementor(originalImplementor);
            }
        }

        private readonly System.Collections.Generic.List<string> LifecycleCallbacks = [];

        [Test]
        public void PollingFailure_ReportsRunningResourceStatesAndRetainsLogs()
        {
            var originalImplementor = Test.Implementor;
            var spy = new SpyTestFrameworkImplementor(originalImplementor);
            Test.ReplaceTestFrameworkImplementor(spy);
            try
            {
                Test.Http("api").Run(HttpMethod.Get, "Person/1").AssertOK();
                Assert.ThrowsAsync<TimeoutException>(() => Test.EventuallyAsync(
                    _ => Task.FromResult("report missing"),
                    _ => false,
                    timeout: TimeSpan.FromMilliseconds(20)));

                Assert.That(spy.Lines.Any(line => line?.StartsWith("api: Running;", StringComparison.Ordinal) == true), Is.True);
                Assert.That(spy.Lines.Any(line => line?.Contains("Get using identifier 1.", StringComparison.Ordinal) == true), Is.True);
                Test.AssertLogContains("Get using identifier 1.", "api");
            }
            finally
            {
                Test.ReplaceTestFrameworkImplementor(originalImplementor);
            }
        }

        [Test]
        public void ResourceReadinessTimeout_ReportsResourceNameAndStates()
        {
            var originalImplementor = Test.Implementor;
            var spy = new SpyTestFrameworkImplementor(originalImplementor);
            Test.ReplaceTestFrameworkImplementor(spy);
            try
            {
                Assert.ThrowsAsync<TimeoutException>(() => Test.WaitForResourceAsync("never-ready", TimeSpan.FromMilliseconds(20)));
                Assert.That(spy.Lines.Any(line => line?.Contains("Waiting for resource 'never-ready' failed:", StringComparison.Ordinal) == true), Is.True);
                Assert.That(spy.Lines, Does.Contain("RESOURCE STATES >"));
            }
            finally
            {
                Test.ReplaceTestFrameworkImplementor(originalImplementor);
            }
        }

        protected override Task OnBeforeStartAsync(DistributedApplication app)
        {
            LifecycleCallbacks.Add("before");
            return Task.CompletedTask;
        }

        protected override async Task OnAfterStartAsync(DistributedApplication app)
        {
            LifecycleCallbacks.Add("after");
            await app.WaitForResourceAsync("api");
        }
    }
}
