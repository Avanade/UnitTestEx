// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Provides <see cref="HttpClient"/> mocking, common to both Tier 1's in-process <see cref="MockHttpClient"/> (a Moq-based <see cref="HttpMessageHandler"/> substitution) and
    /// Tier 2/3's out-of-process <c>AspireHttpMockClient</c> (a thin wrapper over a real WireMock.Net server resource).
    /// </summary>
    /// <remarks>This abstraction allows a single piece of test-authoring code (e.g. a shared <c>static</c> helper method) to configure request/response stubbing identically regardless
    /// of which tier is under test - only the concrete <see cref="IHttpMockClient"/> instance passed in differs. The tier-specific semantics that remain (JSON comparison engine,
    /// sequence-exhaustion behaviour) despite the shared surface are documented on each concrete implementation.</remarks>
    public interface IHttpMockClient
    {
        /// <summary>
        /// Begins configuration of a stubbed request/response mapping.
        /// </summary>
        /// <param name="method">The <see cref="HttpMethod"/> to match; where not specified any method will match.</param>
        /// <param name="requestUri">The relative request URI (path) to match; where not specified any path will match.</param>
        /// <returns>The <see cref="IHttpMockRequest"/> to continue the fluent-style configuration.</returns>
        IHttpMockRequest Request(HttpMethod? method = null, string? requestUri = null);

        /// <summary>
        /// Adds mocked request(s) from the named embedded resource (formatted as either YAML or JSON) within the calling <see cref="Assembly"/>, using the same schema as Tier 1's native
        /// <see cref="MockHttpClient.WithRequestsFromResource{TAssembly}(string)"/>.
        /// </summary>
        /// <typeparam name="TAssembly">The <see cref="System.Type"/> used to infer the <see cref="Assembly"/> that contains the embedded resource.</typeparam>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        Task WithRequestsFromResourceAsync<TAssembly>(string resourceName, CancellationToken cancellationToken = default) => WithRequestsFromResourceAsync(resourceName, typeof(TAssembly).Assembly, cancellationToken);

        /// <summary>
        /// Adds mocked request(s) from the named embedded resource (formatted as either YAML or JSON), using the same schema as Tier 1's native <see cref="MockHttpClient.WithRequestsFromResource(string, Assembly?)"/>.
        /// </summary>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name).</param>
        /// <param name="assembly">The <see cref="Assembly"/> that contains the embedded resource; defaults to the calling <see cref="Assembly"/> where not specified.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <remarks>Works identically regardless of which tier's <see cref="IHttpMockClient"/> is supplied, composed purely from this interface's other members - see <see cref="HttpMockResourceConfig"/>
        /// for the shared implementation, including the one intentional behavioral difference from Tier 1's native method (how a request entry that omits <c>body</c> is matched).</remarks>
        Task WithRequestsFromResourceAsync(string resourceName, Assembly? assembly = null, CancellationToken cancellationToken = default)
            => HttpMockResourceConfig.AddRequestsFromResourceAsync(this, resourceName, assembly ?? Assembly.GetCallingAssembly(), cancellationToken);

        /// <summary>
        /// Declares and applies a stateful scenario - a set of request/response transitions between named states (e.g. a payment authorized, then captured or voided) - returning the
        /// <see cref="IHttpMockScenario"/> to observe, await, reset and verify its state.
        /// </summary>
        /// <param name="name">The scenario name; must be unique for the client (it is used for diagnostics and isolates the scenario's state, e.g. per correlation identifier).</param>
        /// <param name="configure">The action to declare the scenario transitions (see <see cref="IHttpMockScenarioBuilder.Request(HttpMethod?, string?)"/>).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The applied <see cref="IHttpMockScenario"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown where the declaration is invalid (see <see cref="IHttpMockScenarioTransition"/>), or a scenario with the same name already exists.</exception>
        /// <exception cref="NotSupportedException">Thrown by this default implementation; both <see cref="MockHttpClient"/> (Tier 1) and <c>AspireHttpMockClient</c> (Tier 2/3) implement
        /// scenarios, so this only applies to a third-party <see cref="IHttpMockClient"/> implementation.</exception>
        /// <remarks>The whole declaration is validated before anything is applied. Scenario names isolate <i>state</i>, not <i>traffic</i>: where several scenarios could match the same request
        /// (e.g. parallel tests sharing a WireMock.Net resource), distinguish them with correlating request matchers (path or body).</remarks>
        Task<IHttpMockScenario> ScenarioAsync(string name, Action<IHttpMockScenarioBuilder> configure, CancellationToken cancellationToken = default)
            => throw new NotSupportedException($"{GetType().Name} does not support stateful HTTP mock scenarios.");

        /// <summary>
        /// Declares and applies a stateful scenario with a unique, generated name; see <see cref="ScenarioAsync(string, Action{IHttpMockScenarioBuilder}, CancellationToken)"/>.
        /// </summary>
        /// <param name="configure">The action to declare the scenario transitions (see <see cref="IHttpMockScenarioBuilder.Request(HttpMethod?, string?)"/>).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The applied <see cref="IHttpMockScenario"/>.</returns>
        Task<IHttpMockScenario> ScenarioAsync(Action<IHttpMockScenarioBuilder> configure, CancellationToken cancellationToken = default) => ScenarioAsync($"scenario-{Guid.NewGuid():N}", configure, cancellationToken);
    }
}
