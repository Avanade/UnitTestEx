// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using UnitTestEx.Mocking;

namespace UnitTestEx
{
    /// <summary>
    /// Provides the means to declare the request/response transitions of a stateful <see cref="IHttpMockScenario"/> (see <see cref="IHttpMockClient.ScenarioAsync(string, System.Action{IHttpMockScenarioBuilder}, System.Threading.CancellationToken)"/>).
    /// </summary>
    /// <remarks>Common to both Tier 1's <see cref="MockHttpClientScenarioBuilder"/> and Tier 2/3's <c>AspireHttpMockScenarioBuilder</c>. The declaration is synchronous and is validated as a
    /// whole before anything is applied.</remarks>
    public interface IHttpMockScenarioBuilder
    {
        /// <summary>
        /// Begins the declaration of a scenario transition for the specified request.
        /// </summary>
        /// <param name="method">The <see cref="HttpMethod"/> to match; where not specified the tier's <see cref="IHttpMockClient.Request(HttpMethod?, string?)"/> default applies.</param>
        /// <param name="requestUri">The relative request URI (path) to match.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to continue the fluent-style configuration.</returns>
        IHttpMockScenarioTransition Request(HttpMethod? method = null, [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri = null);
    }
}
