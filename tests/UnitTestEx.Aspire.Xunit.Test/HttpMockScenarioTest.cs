// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Aspire.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnitTestEx;
using UnitTestEx.Abstractions;
using UnitTestEx.Aspire.HttpMock;
using UnitTestEx.Mocking;
using WireMock.Admin.Mappings;
using WireMock.Admin.Requests;
using WireMock.Admin.Scenarios;
using WireMock.Client;
using Xunit;
using Xunit.Abstractions;

namespace UnitTestEx.Aspire.Xunit.Test
{
    /// <summary>
    /// Exercises the Tier 2/3 stateful WireMock.Net scenario API and request-journal helpers against a real mock-host process.
    /// </summary>
    public class HttpMockScenarioTest : UnitTestBase
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="HttpMockScenarioTest"/> class.
        /// </summary>
        /// <param name="output">The xUnit test output helper.</param>
        public HttpMockScenarioTest(ITestOutputHelper output) : base(output) { }

        /// <summary>
        /// Proves initial state, state-preserving reads, multi-source replay and per-transition verification.
        /// </summary>
        [Fact]
        public async Task Scenario_StartsInitial_PreservesStateAndSupportsReplay()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .WithResourceEnvironment("api", "SpecialKey", "VerySpecialValue")
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            var scenario = await tester.HttpMock("mockhost").ScenarioAsync("payment-p1", s =>
            {
                s.Request(HttpMethod.Post, "/payments/authorizations").WithJsonBody(new { reference = "p1" })
                    .From(HttpMockState.Initial).To("authorized").Named("authorize").Times(Times.Once())
                    .Respond.WithJson(new { id = "p1", status = "approved" });
                s.Request(HttpMethod.Get, "/payments/authorizations/p1")
                    .In("authorized").Named("read").Times(Times.Exactly(2))
                    .Respond.WithJson(new { id = "p1", status = "authorized" });
                s.Request(HttpMethod.Post, "/payments/authorizations/p1/capture")
                    .From("authorized", "captured").To("captured").Named("capture").Times(Times.Exactly(2))
                    .Respond.With(HttpStatusCode.OK);
            });

            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());
            tester.Http("mockhost").Run(HttpMethod.Get, "/payments/authorizations/p1").AssertNotFound();

            tester.Http("mockhost").Run(HttpMethod.Post, "/payments/authorizations", new { reference = "p1" }).AssertOK();
            await scenario.WaitForStateAsync("authorized", TimeSpan.FromSeconds(5));
            tester.Http("mockhost").Run(HttpMethod.Get, "/payments/authorizations/p1").AssertOK();
            tester.Http("mockhost").Run(HttpMethod.Get, "/payments/authorizations/p1").AssertOK();
            Assert.Equal(HttpMockState.Named("authorized"), await scenario.GetStateAsync());

            tester.Http("mockhost").Run(HttpMethod.Post, "/payments/authorizations/p1/capture").AssertOK();
            Assert.Equal(HttpMockState.Named("captured"), await scenario.GetStateAsync());
            tester.Http("mockhost").Run(HttpMethod.Post, "/payments/authorizations/p1/capture").AssertOK();

            await scenario.Transition("authorize").VerifyAsync();
            await scenario.Transition("read").VerifyAsync();
            await scenario.Transition("capture").VerifyAsync();
            await scenario.VerifyAsync();
        }

        /// <summary>
        /// Proves explicit reset-to-initial transitions, per-scenario reset and a useful bounded-wait failure.
        /// </summary>
        [Fact]
        public async Task Scenario_ExplicitResetAndHandleReset_ReturnToInitial()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            var scenario = await tester.HttpMock("mockhost").ScenarioAsync("reset-flow", s =>
            {
                s.Request(HttpMethod.Post, "/reset-flow/start").From(HttpMockState.Initial).To("active").Respond.With();
                s.Request(HttpMethod.Post, "/reset-flow/reset").From("active").To(HttpMockState.Initial).Respond.With();
            });

            tester.Http("mockhost").Run(HttpMethod.Post, "/reset-flow/start").AssertOK();
            Assert.Equal(HttpMockState.Named("active"), await scenario.GetStateAsync());
            tester.Http("mockhost").Run(HttpMethod.Post, "/reset-flow/reset").AssertOK();
            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());

            tester.Http("mockhost").Run(HttpMethod.Post, "/reset-flow/start").AssertOK();
            await scenario.ResetAsync();
            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());

            var ex = await Assert.ThrowsAsync<MockHttpClientException>(() => scenario.WaitForStateAsync("never", TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(10)));
            Assert.Contains("reset-flow", ex.Message);
            Assert.Contains("last observed state was <Initial>", ex.Message);
        }

        /// <summary>
        /// Proves that timeout diagnostics distinguish an unmatched provider call from no call and do not disclose request payloads.
        /// </summary>
        [Fact]
        public async Task Scenario_WaitForStateTimeout_ShowsOnlyUncorrelatedUnmatchedRequestMetadata()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>().ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            var scenario = await tester.HttpMock("mockhost").ScenarioAsync("provider", s =>
                s.Request(HttpMethod.Post, "/provider/users").WithQuery("activate", "true").WithAnyBody()
                    .From(HttpMockState.Initial).To("active").Respond.With());

            var timeout = TimeSpan.FromMilliseconds(500);
            var noCall = await Assert.ThrowsAsync<MockHttpClientException>(() => scenario.WaitForStateAsync("active", timeout));
            Assert.Contains("last observed state was <Initial>", noCall.Message);
            Assert.DoesNotContain("unmatched", noCall.Message);

            using var client = ((IHttpClientSource)tester).CreateHttpClient("mockhost");
            for (var i = 0; i < 3; i++)
            {
                using var unrelated = await client.GetAsync($"/unrelated/{i}");
                Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "/provider/users?activate=wrong-query-secret") { Content = new StringContent("body-secret") };
            request.Headers.Add("X-Test-Secret", "header-secret");
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            var unmatched = await Assert.ThrowsAsync<MockHttpClientException>(() => scenario.WaitForStateAsync("active", timeout));
            Assert.StartsWith(noCall.Message, unmatched.Message);
            Assert.Contains("not correlated to this scenario", unmatched.Message);
            Assert.Contains("POST /provider/users (query names: activate)", unmatched.Message);
            Assert.Contains("GET /unrelated/2", unmatched.Message);
            Assert.Contains("GET /unrelated/1", unmatched.Message);
            Assert.DoesNotContain("/unrelated/0", unmatched.Message);
            Assert.DoesNotContain("secret", unmatched.Message);
            Assert.DoesNotContain("X-Test-Secret", unmatched.Message);
        }

        /// <summary>
        /// Proves a failed journal lookup leaves the original timeout intact and caller cancellation during lookup is propagated.
        /// </summary>
        [Fact]
        public async Task Scenario_WaitForStateTimeout_PreservesTimeoutOnJournalFailureAndPropagatesCancellation()
        {
            var admin = new Mock<IWireMockAdminApi>(MockBehavior.Strict);
            admin.Setup(a => a.GetScenariosAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new ScenarioStateModel { Name = "provider" }]);
            admin.Setup(a => a.GetRequestsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("Journal unavailable"));
            (string? Name, AspireHttpMockedRequest Request, bool HasExpectation)[] transitions = [];
            var scenario = (AspireHttpMockScenario)Activator.CreateInstance(typeof(AspireHttpMockScenario), BindingFlags.Instance | BindingFlags.NonPublic, null, ["provider", admin.Object, transitions], null)!;
            var timeout = TimeSpan.FromMilliseconds(100);

            var error = await Assert.ThrowsAsync<MockHttpClientException>(() => scenario.WaitForStateAsync("active", timeout));
            Assert.Equal($"Scenario 'provider' did not reach state 'active' within {timeout}; the last observed state was <Initial>.", error.Message);
            admin.Verify(a => a.GetRequestsAsync(It.IsAny<CancellationToken>()), Times.Once());

            var pending = new TaskCompletionSource<System.Collections.Generic.IList<LogEntryModel>>();
            admin.Setup(a => a.GetRequestsAsync(It.IsAny<CancellationToken>())).Returns(pending.Task);
            var stalled = await Assert.ThrowsAsync<MockHttpClientException>(() => scenario.WaitForStateAsync("active", timeout).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(error.Message, stalled.Message);

            admin.Setup(a => a.GetRequestsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("Journal unavailable"));
            var pendingScenarios = new TaskCompletionSource<System.Collections.Generic.IList<ScenarioStateModel>>();
            admin.Setup(a => a.GetScenariosAsync(It.IsAny<CancellationToken>())).Returns(pendingScenarios.Task);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var stateLookup = await Assert.ThrowsAsync<MockHttpClientException>(() => scenario.WaitForStateAsync("active", timeout).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Contains("last observed state was <not observed>", stateLookup.Message);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
            admin.Setup(a => a.GetScenariosAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new ScenarioStateModel { Name = "provider" }]);

            using var cancellation = new CancellationTokenSource();
            admin.Setup(a => a.GetRequestsAsync(It.IsAny<CancellationToken>())).Returns(() =>
            {
                cancellation.Cancel();
                return pending.Task;
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scenario.WaitForStateAsync("active", timeout, cancellationToken: cancellation.Token));
        }

        /// <summary>
        /// Proves scenario declarations reject invalid starts, whitespace states, and ambiguous request/source pairs before applying mappings.
        /// </summary>
        [Fact]
        public async Task Scenario_InvalidDeclarationsFailBeforeApplying()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            var client = tester.HttpMock("mockhost");
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("missing-initial", s =>
                s.Request(HttpMethod.Get, "/invalid").From("active").Respond.With()));
            Assert.Contains("Initial", ex.Message);

            var invalidState = await Assert.ThrowsAsync<ArgumentException>(() => client.ScenarioAsync("whitespace-state", s =>
                s.Request(HttpMethod.Get, "/invalid").From(HttpMockState.Initial).To(" ").Respond.With()));
            Assert.Contains("whitespace", invalidState.Message, StringComparison.OrdinalIgnoreCase);

            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("ambiguous", s =>
            {
                s.Request(HttpMethod.Get, "/same").From(HttpMockState.Initial).To("active").Respond.With();
                s.Request(HttpMethod.Get, "/same").From(HttpMockState.Initial).To("other").Respond.With();
            }));
            Assert.Contains("ambiguous", ex.Message, StringComparison.OrdinalIgnoreCase);

            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("json-whitespace-ambiguous", s =>
            {
                s.Request(HttpMethod.Post, "/same-json").WithJsonBody("""{"id":1}""").From(HttpMockState.Initial).To("active").Respond.With();
                s.Request(HttpMethod.Post, "/same-json").WithJsonBody("""{ "id" : 1 }""").From(HttpMockState.Initial).To("other").Respond.With();
            }));
            Assert.Contains("ambiguous", ex.Message, StringComparison.OrdinalIgnoreCase);

            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("ignored-json-ambiguous", s =>
            {
                s.Request(HttpMethod.Post, "/same-ignored").WithJsonBody(new { id = "p1", amount = 1m }, "amount").From(HttpMockState.Initial).To("active").Respond.With();
                s.Request(HttpMethod.Post, "/same-ignored").WithJsonBody(new { id = "p1", amount = 2m }, "amount").From(HttpMockState.Initial).To("other").Respond.With();
            }));
            Assert.Contains("ambiguous", ex.Message, StringComparison.OrdinalIgnoreCase);

            Assert.Empty(await (await client.GetAdminApiAsync()).GetMappingsAsync());

            _ = await client.ScenarioAsync("duplicate-name", s =>
                s.Request(HttpMethod.Get, "/first").From(HttpMockState.Initial).To("active").Respond.With());
            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("duplicate-name", s =>
                s.Request(HttpMethod.Get, "/second").From(HttpMockState.Initial).To("active").Respond.With()));
            Assert.Contains("already in use", ex.Message, StringComparison.OrdinalIgnoreCase);

            _ = await client.ScenarioAsync("different-json-matchers", s =>
            {
                s.Request(HttpMethod.Post, "/different-matchers").WithJsonBody("""{"id":1}""").From(HttpMockState.Initial).To("strict").Respond.With();
                s.Request(HttpMethod.Post, "/different-matchers").WithJsonBodyPartial("""{"id":1}""").From(HttpMockState.Initial).To("partial").Respond.With();
            });
        }

        /// <summary>
        /// Proves a raw scenario mapping without a destination resets WireMock.Net state, and that the public escape hatch preserves a supplied identifier for verification.
        /// </summary>
        [Fact]
        public async Task ApplyMappingAsync_RawScenarioWithoutDestinationResetsToInitial()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            var client = tester.HttpMock("mockhost");
            var scenario = await client.ScenarioAsync("raw-reset", s =>
                s.Request(HttpMethod.Post, "/raw-reset/start").From(HttpMockState.Initial).To("active").Respond.With());
            var mappingId = Guid.NewGuid();
            var raw = await client.ApplyMappingAsync(new MappingModel
            {
                Guid = mappingId,
                Scenario = "raw-reset",
                WhenStateIs = "active",
                Request = new RequestModel { Methods = ["POST"], Path = "/raw-reset/read" },
                Response = new ResponseModel { StatusCode = (int)HttpStatusCode.OK }
            }, Times.Once());

            tester.Http("mockhost").Run(HttpMethod.Post, "/raw-reset/start").AssertOK();
            Assert.Equal(HttpMockState.Named("active"), await scenario.GetStateAsync());
            tester.Http("mockhost").Run(HttpMethod.Post, "/raw-reset/read").AssertOK();
            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());
            Assert.Equal(mappingId, raw.MappingId);
            await raw.VerifyAsync();
        }

        /// <summary>
        /// Proves journal path decoding/body filtering, eventual request verification, and unmatched-request diagnostics.
        /// </summary>
        [Fact]
        public async Task RequestJournal_ReceivedEventuallyAndUnmatchedHelpersWork()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            var client = tester.HttpMock("mockhost");
            await client.ResetAsync();
            var stub = await client.Request(HttpMethod.Post, "/journal/with space")
                .WithJsonBody(new { note = "arrived" })
                .Respond.WithAsync(HttpStatusCode.Accepted);

            await client.AssertNoUnmatchedRequestsAsync();
            var request = Task.Run(async () =>
            {
                await Task.Delay(150);
                tester.Http("mockhost").Run(HttpMethod.Post, "/journal/with%20space", new { note = "arrived" }).AssertAccepted();
            });

            await stub.VerifyEventuallyAsync(TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(25));
            await request;
            Assert.True(await client.ReceivedAsync(HttpMethod.Post, "/journal/with space", "arrived"));
            Assert.False(await client.ReceivedAsync(HttpMethod.Get, "/journal/with space"));

            tester.Http("mockhost").Run(HttpMethod.Get, "/journal/unmatched").AssertNotFound();
            var ex = await Assert.ThrowsAsync<MockHttpClientException>(() => client.AssertNoUnmatchedRequestsAsync());
            Assert.Contains("/journal/unmatched", ex.Message);
        }

        /// <summary>
        /// Proves partial JSON matching permits extra nested object properties but compares required array, null and scalar values consistently for request and scenario matchers.
        /// </summary>
        [Fact]
        public async Task HttpMock_WithJsonBodyPartial_MatchesNestedObjectsArraysNullAndScalars()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            const string pattern = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"pattern"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}]}""";
            const string valid = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"runtime","locale":"en"},"lines":[{"sku":"A","quantity":2,"label":"one"},{"sku":"B","quantity":1,"label":"two"}],"extra":true}""";
            const string wrongScalar = """{"id":"p1","details":{"active":true,"count":4,"memo":null,"volatile":"runtime","locale":"en"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}],"extra":true}""";
            const string wrongNull = """{"id":"p1","details":{"active":true,"count":3,"memo":"not-null","volatile":"runtime","locale":"en"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}]}""";
            const string missingNull = """{"id":"p1","details":{"active":true,"count":3,"volatile":"runtime","locale":"en"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1}],"extra":true}""";
            const string wrongArrayItem = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"runtime"},"lines":[{"sku":"X","quantity":2},{"sku":"B","quantity":1}]}""";
            const string extraArrayElement = """{"id":"p1","details":{"active":true,"count":3,"memo":null,"volatile":"runtime"},"lines":[{"sku":"A","quantity":2},{"sku":"B","quantity":1},{"sku":"C","quantity":5}]}""";

            var client = tester.HttpMock("mockhost");
            var request = await client.Request(HttpMethod.Post, "/partial/request")
                .WithJsonBodyPartial(pattern, "details.volatile")
                .Respond.WithAsync(HttpStatusCode.OK);

            using var httpClient = ((IHttpClientSource)tester).CreateHttpClient("mockhost");
            using var validRequest = await httpClient.PostAsync("/partial/request", new StringContent(valid, System.Text.Encoding.UTF8, "application/json"));
            using var wrongScalarRequest = await httpClient.PostAsync("/partial/request", new StringContent(wrongScalar, System.Text.Encoding.UTF8, "application/json"));
            using var wrongNullRequest = await httpClient.PostAsync("/partial/request", new StringContent(wrongNull, System.Text.Encoding.UTF8, "application/json"));
            using var missingNullRequest = await httpClient.PostAsync("/partial/request", new StringContent(missingNull, System.Text.Encoding.UTF8, "application/json"));
            using var wrongArrayItemRequest = await httpClient.PostAsync("/partial/request", new StringContent(wrongArrayItem, System.Text.Encoding.UTF8, "application/json"));
            using var extraArrayElementRequest = await httpClient.PostAsync("/partial/request", new StringContent(extraArrayElement, System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, validRequest.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, wrongScalarRequest.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, wrongNullRequest.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, missingNullRequest.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, wrongArrayItemRequest.StatusCode);
            Assert.Equal(HttpStatusCode.OK, extraArrayElementRequest.StatusCode);
            await request.VerifyAsync();

            var arrayPathRequest = await client.Request(HttpMethod.Post, "/partial/array-path")
                .WithJsonBodyPartial("""{"lines":[{"sku":"A","quantity":1}]}""", "lines.quantity")
                .Respond.WithAsync(HttpStatusCode.OK);
            using var ignoredArrayPropertyRequest = await httpClient.PostAsync("/partial/array-path", new StringContent("""{"lines":[{"sku":"A","quantity":9}]}""", System.Text.Encoding.UTF8, "application/json"));
            using var differentArrayItemRequest = await httpClient.PostAsync("/partial/array-path", new StringContent("""{"lines":[{"sku":"B","quantity":9}]}""", System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, ignoredArrayPropertyRequest.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, differentArrayItemRequest.StatusCode);
            await arrayPathRequest.VerifyAsync();

            var scenario = await client.ScenarioAsync("partial-transition", s =>
                s.Request(HttpMethod.Post, "/partial/scenario").WithJsonBodyPartial(pattern, "details.volatile")
                    .From(HttpMockState.Initial).To("matched").Respond.With(HttpStatusCode.OK));
            using var wrongScenarioRequest = await httpClient.PostAsync("/partial/scenario", new StringContent(wrongScalar, System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.NotFound, wrongScenarioRequest.StatusCode);
            Assert.Equal(HttpMockState.Initial, await scenario.GetStateAsync());
            using var validScenarioRequest = await httpClient.PostAsync("/partial/scenario", new StringContent(valid, System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, validScenarioRequest.StatusCode);
            Assert.Equal(HttpMockState.Named("matched"), await scenario.GetStateAsync());
        }

        /// <summary>
        /// Proves the shared query matcher translates to WireMock.Net parameter matching with the same semantics as Tier 1: encoded, reordered parameters (ignoring extras) match; missing,
        /// different or differently-cased ones do not; for requests and scenario transitions, including order-agnostic ambiguity validation.
        /// </summary>
        [Fact]
        public async Task HttpMock_WithQuery_MatchesEncodedOrderIndependentParameters_ForRequestsAndScenarios()
        {
            await using var tester = AspireTester.Create<Projects.UnitTestEx_Aspire_AppHost>()
                .ErrorWhenLogContains(LogLevel.None);
            await tester.WaitForResourceAsync("mockhost");

            IHttpMockClient client = tester.HttpMock("mockhost");
            var stub = await client.Request(HttpMethod.Post, "/api/v1/users").WithQuery("activate", "true").WithQuery("note", "a b").Times(Times.Exactly(2)).WithNoBody().Respond.WithAsync(HttpStatusCode.Created);

            using var httpClient = ((IHttpClientSource)tester).CreateHttpClient("mockhost");
            async Task<HttpStatusCode> PostAsync(string uri) { using var res = await httpClient.PostAsync(uri, null); return res.StatusCode; }

            Assert.Equal(HttpStatusCode.Created, await PostAsync("/api/v1/users?activate=true&note=a%20b"));
            Assert.Equal(HttpStatusCode.Created, await PostAsync("/api/v1/users?note=a+b&extra=1&activate=true"));
            Assert.Equal(HttpStatusCode.NotFound, await PostAsync("/api/v1/users?note=a%20b"));
            Assert.Equal(HttpStatusCode.NotFound, await PostAsync("/api/v1/users?activate=false&note=a%20b"));
            Assert.Equal(HttpStatusCode.NotFound, await PostAsync("/api/v1/users?Activate=true&note=a%20b"));
            Assert.Equal(HttpStatusCode.NotFound, await PostAsync("/api/v1/users"));
            await stub.VerifyAsync();

            var okta = await client.ScenarioAsync("okta-user", s =>
                s.Request(HttpMethod.Post, "/api/v1/okta/users").Named("create").WithQuery("activate", "true").WithNoBody()
                    .From(HttpMockState.Initial).To("created").Respond.With(HttpStatusCode.OK));

            Assert.Equal(HttpStatusCode.NotFound, await PostAsync("/api/v1/okta/users?activate=false"));
            Assert.Equal(HttpMockState.Initial, await okta.GetStateAsync());
            Assert.Equal(HttpStatusCode.OK, await PostAsync("/api/v1/okta/users?activate=true"));
            Assert.Equal(HttpMockState.Named("created"), await okta.GetStateAsync());
            await okta.Transition("create").VerifyAsync();

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("query-ambiguous", s =>
            {
                s.Request(HttpMethod.Get, "/users").WithQuery("a", "1").WithQuery("b", "2").From(HttpMockState.Initial).To("x");
                s.Request(HttpMethod.Get, "/users").WithQuery("b", "2").WithQuery("a", "1").From(HttpMockState.Initial).To("y");
            }));
            Assert.Contains("ambiguous", ex.Message);
            Assert.Throws<ArgumentException>(() => client.Request(HttpMethod.Get, "/users").WithQuery("ids", "1,2"));
        }
    }
}
