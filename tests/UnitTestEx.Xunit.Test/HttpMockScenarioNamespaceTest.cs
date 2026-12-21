// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Net;
using System.Net.Http;
using UnitTestEx;
using Xunit;

namespace HttpMockScenarioNamespaceRegression
{
    /// <summary>
    /// Verifies consumers can use the scenario contract without importing UnitTestEx.Mocking and colliding with its factory type.
    /// </summary>
    public class HttpMockScenarioNamespaceTest
    {
        /// <summary>
        /// Proves the scenario state and contract types are available from the root UnitTestEx namespace.
        /// </summary>
        [Fact]
        public void ScenarioContract_CompilesWithRootNamespaceOnly()
        {
            using var factory = MockHttpClientFactory.Create();
            var client = factory.CreateClient("scenario-namespace", new Uri("https://scenario-namespace"));
            IHttpMockScenario scenario = client.Scenario("root-api", s =>
                s.Request(HttpMethod.Get, "root-api").From(HttpMockState.Initial).To("ready").Respond.With(HttpStatusCode.OK));

            Assert.Equal("root-api", scenario.Name);
        }
    }
}
