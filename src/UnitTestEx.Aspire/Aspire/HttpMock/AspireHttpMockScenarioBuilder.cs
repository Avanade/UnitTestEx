// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using UnitTestEx.Mocking;

namespace UnitTestEx.Aspire.HttpMock
{
    /// <summary>
    /// Provides the means to declare the transitions of a Tier 2/3 <see cref="AspireHttpMockScenario"/> (see <see cref="AspireHttpMockClient.ScenarioAsync(string, Action{AspireHttpMockScenarioBuilder}, System.Threading.CancellationToken)"/>).
    /// </summary>
    public sealed class AspireHttpMockScenarioBuilder : IHttpMockScenarioBuilder
    {
        private readonly AspireHttpMockClient _client;
        private readonly List<AspireHttpMockScenarioTransition> _transitions = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="AspireHttpMockScenarioBuilder"/> class.
        /// </summary>
        /// <param name="client">The owning <see cref="AspireHttpMockClient"/>.</param>
        internal AspireHttpMockScenarioBuilder(AspireHttpMockClient client) => _client = client;

        /// <summary>
        /// Gets the declared transitions in declaration order.
        /// </summary>
        internal IReadOnlyList<AspireHttpMockScenarioTransition> Transitions => _transitions;

        /// <summary>
        /// Begins the declaration of a scenario transition for the specified request.
        /// </summary>
        /// <param name="method">The <see cref="HttpMethod"/> to match; where not specified any method will match.</param>
        /// <param name="requestUri">The relative request URI (path) to match (exact match); where not specified any path will match. A leading '/' is not required; where absent one is added automatically.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to continue the fluent-style configuration.</returns>
        public AspireHttpMockScenarioTransition Request(HttpMethod? method = null, [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri = null)
        {
            var transition = new AspireHttpMockScenarioTransition(_client, method, requestUri);
            _transitions.Add(transition);
            return transition;
        }

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioBuilder.Request(HttpMethod? method, string? requestUri) => Request(method, requestUri);
    }
}
