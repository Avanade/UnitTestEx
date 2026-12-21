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

            using var cancellation = new System.Threading.CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => payment.WaitForStateAsync("authorized", TimeSpan.FromSeconds(1), cancellationToken: cancellation.Token));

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

            Assert.Contains("is ambiguous", await InvalidAsync(s =>
            {
                s.Request(HttpMethod.Post, "json").WithJsonBody("""{"id":1}""").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Post, "json").WithJsonBody("""{ "id" : 1 }""").From(HttpMockState.Initial).To("y");
            }));

            Assert.Contains("is ambiguous", await InvalidAsync(s =>
            {
                s.Request(HttpMethod.Post, "ignored").WithJsonBody(new { id = "p1", amount = 1m }, "amount").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Post, "ignored").WithJsonBody(new { id = "p1", amount = 2m }, "amount").From(HttpMockState.Initial).To("y");
            }));

            Assert.Throws<ArgumentException>(() => (HttpMockState)" ");
            Assert.Throws<ArgumentException>(() => HttpMockState.Named(null!));

            // Nothing was applied by the failed declarations.
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.GetAsync("a"));

            await client.ScenarioAsync("unique", s => s.Request(HttpMethod.Get, "a").From(HttpMockState.Initial).To("x"));
            Assert.Contains("already exists", (await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("unique", s => s.Request(HttpMethod.Get, "b").From(HttpMockState.Initial).To("x")))).Message);
        }

        /// <summary>
        /// Proves scenario names are reserved during configuration and WithoutMocking rejects already configured scenarios.
        /// </summary>
        [Fact]
        public void Scenario_RegistrationReservesNameAndBlocksWithoutMocking()
        {
            using var factory = MockHttpClientFactory.Create();
            var client = factory.CreateClient("scenario-registration", new Uri("https://scenario-registration"));

            var ex = Assert.Throws<InvalidOperationException>(() => client.Scenario("duplicate", outer =>
            {
                outer.Request(HttpMethod.Get, "first").From(HttpMockState.Initial).To("ready");
                client.Scenario("duplicate", inner => inner.Request(HttpMethod.Get, "second").From(HttpMockState.Initial).To("ready"));
            }));
            Assert.Contains("already exists", ex.Message);

            _ = client.Scenario("duplicate", s => s.Request(HttpMethod.Get, "first").From(HttpMockState.Initial).To("ready"));
            ex = Assert.Throws<InvalidOperationException>(() => client.WithoutMocking());
            Assert.Contains(nameof(client.Scenario), ex.Message);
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

        /// <summary>
        /// Proves eventual verification bounds implementations that ignore cancellation.
        /// </summary>
        [Fact]
        public async Task VerifyEventuallyAsync_TimesOutWhenRequestIgnoresCancellation()
        {
            var sw = Stopwatch.StartNew();
            var request = (IHttpMockedRequest)new NeverCompletingMockedRequest();
            var ex = await Assert.ThrowsAsync<MockHttpClientException>(() => request.VerifyEventuallyAsync(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(10)));
            Assert.Contains("did not complete within", ex.Message);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
        }

        /// <summary>
        /// Proves partial JSON matching permits extra nested object properties but compares required array, null and scalar values consistently for request and scenario matchers.
        /// </summary>
        [Fact]
        public async Task WithJsonBodyPartial_MatchesNestedObjectsArraysNullAndScalars_ForRequestsAndScenarios()
        {
            var (_, client, hc) = Create();
            const string pattern = """{"id":"p1","details":{"active":true,"count":3,"memo":null},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}]}""";
            const string valid = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"locale":"en","volatile":"runtime"},"lines":[{"sku":"A","quantity":2,"label":"one"},{"sku":"B","quantity":1,"label":"two"}],"extra":true}""";
            const string wrongScalar = """{"id":"p1","details":{"active":true,"count":4,"memo":null,"locale":"en","volatile":"runtime"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}],"extra":true}""";
            const string wrongNull = """{"id":"p1","details":{"active":true,"count":3,"memo":"not-null","locale":"en","volatile":"runtime"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}]}""";
            const string missingNull = """{"id":"p1","details":{"active":true,"count":3,"locale":"en","volatile":"runtime"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}],"extra":true}""";
            const string wrongArrayItem = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"runtime"},"lines":[{"sku":"X","quantity":2},{"sku":"B","quantity":1}]}""";
            const string extraArrayElement = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"runtime"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1},{"sku":"C","quantity":5}]}""";

            var request = await client.Request(HttpMethod.Post, "partial/request")
                .WithJsonBodyPartial("""{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"pattern"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}]}""", "details.volatile")
                .Respond.WithAsync(HttpStatusCode.OK);

            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("partial/request", new StringContent(valid, System.Text.Encoding.UTF8, "application/json"))).StatusCode);
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("partial/request", new StringContent(wrongScalar, System.Text.Encoding.UTF8, "application/json")));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("partial/request", new StringContent(wrongNull, System.Text.Encoding.UTF8, "application/json")));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("partial/request", new StringContent(missingNull, System.Text.Encoding.UTF8, "application/json")));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("partial/request", new StringContent(wrongArrayItem, System.Text.Encoding.UTF8, "application/json")));
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("partial/request", new StringContent(extraArrayElement, System.Text.Encoding.UTF8, "application/json"))).StatusCode);
            await request.VerifyAsync();

            var scenario = await client.ScenarioAsync("partial-transition", s =>
                s.Request(HttpMethod.Post, "partial/scenario").WithJsonBodyPartial(pattern)
                    .From(HttpMockState.Initial).To("matched").Respond.With(HttpStatusCode.OK));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("partial/scenario", new StringContent(wrongScalar, System.Text.Encoding.UTF8, "application/json")));
            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("partial/scenario", new StringContent(valid, System.Text.Encoding.UTF8, "application/json"))).StatusCode);
            Assert.Equal(HttpMockState.Named("matched"), await scenario.GetStateAsync());

            var arrayPathRequest = await client.Request(HttpMethod.Post, "partial/array-path")
                .WithJsonBodyPartial("""{"lines":[{"sku":"A","quantity":1}]}""", "lines.quantity")
                .Respond.WithAsync(HttpStatusCode.OK);
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("partial/array-path", new StringContent("""{"lines":[{"sku":"A","quantity":9}]}""", System.Text.Encoding.UTF8, "application/json"))).StatusCode);
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("partial/array-path", new StringContent("""{"lines":[{"sku":"B","quantity":9}]}""", System.Text.Encoding.UTF8, "application/json")));
            await arrayPathRequest.VerifyAsync();

            await client.ScenarioAsync("different-json-matchers", s =>
            {
                s.Request(HttpMethod.Post, "different-matchers").WithJsonBody("""{"id":1}""").From(HttpMockState.Initial).To("strict");
                s.Request(HttpMethod.Post, "different-matchers").WithJsonBodyPartial("""{"id":1}""").From(HttpMockState.Initial).To("partial");
            });
        }

        private sealed class NeverCompletingMockedRequest : IHttpMockedRequest
        {
            private readonly TaskCompletionSource<object> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>
            /// Returns a task that deliberately ignores the supplied cancellation token.
            /// </summary>
            public Task VerifyAsync(System.Threading.CancellationToken cancellationToken = default) => _completion.Task;
        }

        /// <summary>
        /// Proves the shared query matcher accepts encoded, reordered parameters (ignoring extras) and rejects missing, different or differently-cased ones, for requests and scenario transitions.
        /// </summary>
        [Fact]
        public async Task WithQuery_MatchesEncodedOrderIndependentParameters_ForRequestsAndScenarios()
        {
            var (_, client, hc) = Create();
            var stub = await client.Request(HttpMethod.Post, "api/v1/users").WithQuery("activate", "true").WithQuery("note", "a b").Times(Times.Exactly(2)).WithNoBody().Respond.WithAsync(HttpStatusCode.Created);

            Assert.Equal(HttpStatusCode.Created, (await hc.PostAsync("api/v1/users?activate=true&note=a%20b", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await hc.PostAsync("api/v1/users?note=a+b&extra=1&activate=true", null)).StatusCode);
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("api/v1/users?note=a%20b", null));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("api/v1/users?activate=false&note=a%20b", null));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("api/v1/users?Activate=true&note=a%20b", null));
            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("api/v1/users", null));
            await stub.VerifyAsync();

            var okta = await client.ScenarioAsync("okta-user", s =>
                s.Request(HttpMethod.Post, "api/v1/okta/users").Named("create").WithQuery("activate", "true").WithNoBody()
                    .From(HttpMockState.Initial).To("created").Respond.With(HttpStatusCode.OK));

            await Assert.ThrowsAsync<MockHttpClientException>(() => hc.PostAsync("api/v1/okta/users?activate=false", null));
            Assert.Equal(HttpMockState.Initial, await okta.GetStateAsync());
            Assert.Equal(HttpStatusCode.OK, (await hc.PostAsync("api/v1/okta/users?activate=true", null)).StatusCode);
            Assert.Equal(HttpMockState.Named("created"), await okta.GetStateAsync());
            await okta.Transition("create").VerifyAsync();
        }

        /// <summary>
        /// Proves query matcher validation: comma values and request URIs with an existing query string are rejected, and reordered query matchers are detected as scenario ambiguity.
        /// </summary>
        [Fact]
        public async Task WithQuery_ValidatesValuesUriAndAmbiguity()
        {
            var (_, client, _) = Create();
            Assert.Throws<ArgumentException>(() => client.Request(HttpMethod.Get, "users").WithQuery("ids", "1,2"));
            Assert.Throws<ArgumentException>(() => client.Request(HttpMethod.Get, "users").WithQuery("", "1"));
            Assert.Throws<InvalidOperationException>(() => client.Request(HttpMethod.Get, "users?x=1").WithQuery("activate", "true"));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("query-ambiguous", s =>
            {
                s.Request(HttpMethod.Get, "users").WithQuery("a", "1").WithQuery("b", "2").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Get, "users").WithQuery("b", "2").WithQuery("a", "1").From(HttpMockState.Initial).To("y");
            }));
            Assert.Contains("ambiguous", ex.Message);

            await client.ScenarioAsync("query-distinct", s =>
            {
                s.Request(HttpMethod.Get, "users").WithQuery("a", "1").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Get, "users").WithQuery("a", "2").From(HttpMockState.Initial).To("y");
            });
        }
    }
}
