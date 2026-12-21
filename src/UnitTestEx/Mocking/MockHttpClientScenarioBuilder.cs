// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Provides the means to declare the transitions of a Tier 1 <see cref="MockHttpClientScenario"/> (see <see cref="MockHttpClient.Scenario(string, Action{MockHttpClientScenarioBuilder})"/>).
    /// </summary>
    public sealed class MockHttpClientScenarioBuilder : IHttpMockScenarioBuilder
    {
        private readonly MockHttpClient _client;
        private readonly List<MockHttpClientScenarioTransition> _transitions = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="MockHttpClientScenarioBuilder"/> class.
        /// </summary>
        /// <param name="client">The owning <see cref="MockHttpClient"/>.</param>
        internal MockHttpClientScenarioBuilder(MockHttpClient client) => _client = client;

        /// <summary>
        /// Gets the declared transitions in declaration order.
        /// </summary>
        internal IReadOnlyList<MockHttpClientScenarioTransition> Transitions => _transitions;

        /// <summary>
        /// Begins the declaration of a scenario transition for the specified request.
        /// </summary>
        /// <param name="method">The <see cref="HttpMethod"/>. Defaults to <see cref="HttpMethod.Get"/>.</param>
        /// <param name="requestUri">The string that represents the request <see cref="Uri"/>.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to continue the fluent-style configuration.</returns>
        public MockHttpClientScenarioTransition Request(HttpMethod? method = null, [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri = null)
        {
            var transition = new MockHttpClientScenarioTransition(_client, method, requestUri);
            _transitions.Add(transition);
            return transition;
        }

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioBuilder.Request(HttpMethod? method, string? requestUri) => Request(method, requestUri);
    }
}
