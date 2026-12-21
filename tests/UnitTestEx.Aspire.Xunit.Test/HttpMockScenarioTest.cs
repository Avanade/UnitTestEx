// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Aspire.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using UnitTestEx;
using UnitTestEx.Abstractions;
using UnitTestEx.Aspire.HttpMock;
using UnitTestEx.Mocking;
using WireMock.Admin.Mappings;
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

            Assert.Empty(await (await client.GetAdminApiAsync()).GetMappingsAsync());

            _ = await client.ScenarioAsync("duplicate-name", s =>
                s.Request(HttpMethod.Get, "/first").From(HttpMockState.Initial).To("active").Respond.With());
            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScenarioAsync("duplicate-name", s =>
                s.Request(HttpMethod.Get, "/second").From(HttpMockState.Initial).To("active").Respond.With()));
            Assert.Contains("already in use", ex.Message, StringComparison.OrdinalIgnoreCase);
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
    }
}
