// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Moq;
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using UnitTestEx.Abstractions;
using UnitTestEx.Mocking;
using Xunit;
using Xunit.Abstractions;

namespace UnitTestEx.Xunit.Test
{
    /// <summary>
    /// Exercises Tier 1's stateful <see cref="MockHttpClient"/> scenarios (via the shared <see cref="IHttpMockClient.ScenarioAsync(string, Action{IHttpMockScenarioBuilder}, System.Threading.CancellationToken)"/>
    /// contract) and eventual verification; the equivalent Tier 2/3 (WireMock.Net) behaviour is exercised in UnitTestEx.Aspire.Xunit.Test's <c>HttpMockScenarioTest</c>.
    /// </summary>
    public class HttpMockScenarioTest : UnitTestBase
    {
        public HttpMockScenarioTest(ITestOutputHelper output) : base(output) { }

        private static (Mocking.MockHttpClientFactory Factory, IHttpMockClient Client, HttpClient Http) Create()
        {
            var mcf = MockHttpClientFactory.Create();
            IHttpMockClient client = mcf.CreateClient("XXX", new Uri("https://payments"));
            return (mcf, client, mcf.GetHttpClient("XXX"));
        }

        private static Task<IHttpMockScenario> StubPaymentAsync(IHttpMockClient client, string id) => client.ScenarioAsync($"payment-{id}", s =>
        {
            s.Request(HttpMethod.Post, "api/authorizations").WithJsonBody(new { reference = id, amount = 0m }, "amount")
                .From(HttpMockState.Initial).To("authorized").Respond.WithJson(new { id, status = "approved" });
            s.Request(HttpMethod.Get, $"api/authorizations/{id}")
                .In("authorized", "captured").Respond.WithJson(new { id, status = "read" });
            s.Request(HttpMethod.Post, $"api/authorizations/{id}/capture").Named("capture").Times(Times.Exactly(2))
                .From("authorized", "captured").To("captured").Respond.With(HttpStatusCode.OK);
            s.Request(HttpMethod.Post, $"api/authorizations/{id}/void").Named("void")
                .From("authorized").To("voided").Respond.With(HttpStatusCode.OK);
        });

        [Fact]
        public async Task Scenario_Lifecycle_StartsInitial_PreservesStateOnReads_ReplaysFromMultipleSources()
        {
            var (mcf, client, hc) = Create();
            var payment = await StubPaymentAsync(client, "p1");

            Assert.Equal("payment-p1", payment.Name);
            Assert.Equal(HttpMockState.Initial, await payment.GetStateAsync());

            // Not yet authorized: the read is only valid from 'authorized'/'captured'.
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.GetAsync("api/authorizations/p1"));

            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("api/authorizations", JsonContent.Create(new { reference = "p1", amount = 12.5m }))).StatusCode);
            Assert.Equal(HttpMockState.Named("authorized"), await payment.GetStateAsync());

            // State-preserving reads: two reads then a transition that only matches from the preserved state.
            Assert.Equal(HttpStatusCode.OK, (await hc.GetAsync("api/authorizations/p1")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await hc.GetAsync("api/authorizations/p1")).StatusCode);
            Assert.Equal("authorized", (await payment.GetStateAsync()).Name);

            // Multi-source replay: capture from 'authorized', then again (idempotently) from 'captured'.
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("api/authorizations/p1/capture", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("api/authorizations/p1/capture", null)).StatusCode);
            await payment.WaitForStateAsync("captured", TimeSpan.FromSeconds(1));

            // Void is only valid from 'authorized'.
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("api/authorizations/p1/void", null));

            // Per-transition verification: capture (Times.Exactly(2)) is verified by the scenario; void (no Times) is not, but defaults to at least once when verified directly.
            await payment.VerifyAsync();
            await payment.Transition("capture").VerifyAsync();
            await Assert.ThrowsAsync<MockHttpClientException>(() => payment.Transition("void").VerifyAsync());
            Assert.Throws<ArgumentException>(() => payment.Transition("unknown"));
            mcf.VerifyAll();
        }

        [Fact]
        public async Task Scenario_ExplicitResetToInitial_AndResetAsync()
        {
            var (_, client, hc) = Create();
            var scenario = await client.ScenarioAsync(s =>
            {
                s.Request(HttpMethod.Post, "start").From(HttpMockState.Initial).To("started").Respond.With(HttpStatusCode.Accepted);
                s.Request(HttpMethod.Post, "cancel").From("started").To(HttpMockState.Initial).Respond.With(HttpStatusCode.OK);
            });

            Assert.StartsWith("scenario-", scenario.Name);
            Assert.Equal(HttpStatusCode.Accepted, (await hc.PostAsync("start", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("cancel", null)).StatusCode);
            Assert.True((await scenario.GetStateAsync()).IsInitial);

            // Back in the initial state, so the start transition matches again.
            Assert.Equal(HttpStatusCode.Accepted, (await hc.PostAsync("start", null)).StatusCode);
            Assert.Equal("started", (await scenario.GetStateAsync()).Name);

            await scenario.ResetAsync();
            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());
        }

        [Fact]
        public async Task Scenario_WaitForStateAsync_EventuallyReached_OrTimesOutWithLastObservedState()
        {
            var (_, client, hc) = Create();
            var payment = await StubPaymentAsync(client, "p2");

            var background = Task.Run(async () =>
            {
                await Task.Delay(200);
                await hc.PostAsync("api/authorizations", JsonContent.Create(new { reference = "p2", amount = 1m }));
            });

            await payment.WaitForStateAsync("authorized", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(25));
            await background;

            var ex = await Assert.ThrowsAsync<MockHttpClientException>(() => payment.WaitForStateAsync("captured", TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(25)));
            Assert.Contains("Scenario 'payment-p2' did not reach state 'captured'", ex.Message);
            Assert.Contains("the last observed state was 'authorized'", ex.Message);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => payment.WaitForStateAsync("captured", System.Threading.Timeout.InfiniteTimeSpan));
        }

        [Fact]
        public async Task Scenario_Validation_FailsBeforeAnythingIsApplied()
        {
            var (_, client, hc) = Create();

            async Task<string> InvalidAsync(Action<IHttpMockScenarioBuilder> configure) => (await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("invalid", configure))).Message;

            Assert.Contains("At least one transition must be declared", await InvalidAsync(_ => { }));
            Assert.Contains("must declare its source state(s)", await InvalidAsync(s => s.Request(HttpMethod.Get, "a").To("x")));
            Assert.Contains("must move from <Initial> to a named state", await InvalidAsync(s => s.Request(HttpMethod.Get, "a").From(HttpMockState.Initial)));
            Assert.Contains("is declared more than once", await InvalidAsync(s =>
            {
                s.Request(HttpMethod.Get, "a").Named("dup").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Get, "b").Named("dup").From("x");
            }));

            // Ambiguity is detected after fan-out, comparing the effective request matcher; different bodies on the same endpoint are not ambiguous.
            Assert.Contains("is ambiguous: an identical request is already declared from state 'x'", await InvalidAsync(s =>
            {
                s.Request(HttpMethod.Post, "a").WithBody("one").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Post, "a").WithBody("one").From("x", "y").To("y");
                s.Request(HttpMethod.Post, "a").WithBody("two").From("x");
                s.Request(HttpMethod.Post, "a").WithBody("one").From("x");
            }));

            Assert.Throws<ArgumentException>(() => (HttpMockState)" ");
            Assert.Throws<ArgumentException>(() => HttpMockState.Named(null!));

            // Nothing was applied by the failed declarations.
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.GetAsync("a"));

            await client.ScenarioAsync("unique", s => s.Request(HttpMethod.Get, "a").From(HttpMockState.Initial).To("x"));
            Assert.Contains("already exists", (await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("unique", s => s.Request(HttpMethod.Get, "b").From(HttpMockState.Initial).To("x")))).Message);
        }

        [Fact]
        public async Task VerifyEventuallyAsync_WaitsForAsynchronousInvocation_FailsFastOnOverCount_AndTimesOut()
        {
            var (_, client, hc) = Create();
            var later = await client.Request(HttpMethod.Get, "later").Times(Times.Once()).WithNoBody().Respond.WithAsync(HttpStatusCode.OK);
            var twice = await client.Request(HttpMethod.Get, "twice").Times(Times.Once()).WithNoBody().Respond.WithAsync(HttpStatusCode.OK);
            var never = await client.Request(HttpMethod.Get, "never").Times(Times.Once()).WithNoBody().Respond.WithAsync(HttpStatusCode.OK);

            var background = Task.Run(async () =>
            {
                await Task.Delay(200);
                await hc.GetAsync("later");
            });

            await later.VerifyEventuallyAsync(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(25));
            await background;

            await hc.GetAsync("twice");
            await hc.GetAsync("twice");
            var sw = Stopwatch.StartNew();
            var ex = await Assert.ThrowsAsync<MockHttpClientException>(() => twice.VerifyEventuallyAsync(TimeSpan.FromSeconds(10)));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), "An over-count can never subsequently be satisfied, so must fail immediately.");
            Assert.Contains("invoked 2 times", ex.Message);

            ex = await Assert.ThrowsAsync<MockHttpClientException>(() => never.VerifyEventuallyAsync(TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(25)));
            Assert.Contains("was not satisfied within", ex.Message);
            Assert.Contains("invoked 0 times", ex.Message);
        }
    }
}
