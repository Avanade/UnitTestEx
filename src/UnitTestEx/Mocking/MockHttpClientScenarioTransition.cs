// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Represents a single request/response transition within a Tier 1 <see cref="MockHttpClientScenario"/>; once applied it can be verified (in total, across all of its source states).
    /// </summary>
    /// <remarks>The request matchers have the same semantics as <see cref="MockHttpClientRequest"/>'s; including that where no body matcher is specified the request must have no body.
    /// See <see cref="IHttpMockScenarioTransition"/> for the state semantics.</remarks>
    public sealed class MockHttpClientScenarioTransition : IHttpMockScenarioTransition, IHttpMockedRequest
    {
        private readonly MockHttpClientRequest _request;
        private readonly MockHttpClientResponse _response;
        private readonly string _display;
        private HttpMockState[] _from = [];
        private HttpMockState? _to;
        private bool _applied;

        /// <summary>
        /// Initializes a new instance of the <see cref="MockHttpClientScenarioTransition"/> class.
        /// </summary>
        /// <param name="client">The owning <see cref="MockHttpClient"/>.</param>
        /// <param name="method">The <see cref="HttpMethod"/>. Defaults to <see cref="HttpMethod.Get"/>.</param>
        /// <param name="requestUri">The string that represents the request <see cref="Uri"/>.</param>
        internal MockHttpClientScenarioTransition(MockHttpClient client, HttpMethod? method, string? requestUri)
        {
            _request = new MockHttpClientRequest(client, method ?? HttpMethod.Get, requestUri);
            _response = new MockHttpClientResponse(_request, null);
            _display = $"{(method ?? HttpMethod.Get).Method} {requestUri}";
        }

        /// <summary>
        /// Gets the optional transition name (see <see cref="Named(string)"/>).
        /// </summary>
        public string? Name { get; private set; }

        /// <summary>
        /// Gets the expected <see cref="Moq.Times"/> where explicitly specified.
        /// </summary>
        internal Times? ExpectedTimes { get; private set; }

        /// <summary>
        /// Gets the tier-neutral descriptor used for validation.
        /// </summary>
        internal HttpMockScenarioTransitionDescriptor Descriptor => new(Name, _request, matcher => matcher is MockHttpClientRequest other && _request.HasSameMatcher(other), Name is null ? $"'{_display}'" : $"'{Name}' ({_display})", _from, _to);

        /// <summary>
        /// Gets the <see cref="MockHttpClientResponse"/> to (synchronously) configure the transition's response.
        /// </summary>
        /// <remarks>Where not configured, the response is an empty <see cref="System.Net.HttpStatusCode.OK"/>.</remarks>
        public MockHttpClientResponse Respond => _response;

        /// <summary>
        /// Names the transition so that it can be verified individually via <see cref="MockHttpClientScenario.Transition(string)"/>.
        /// </summary>
        /// <param name="name">The unique (within the scenario) transition name.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition Named(string name) => Configure(() => Name = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A transition name must not be null, empty or whitespace.", nameof(name)) : name);

        /// <summary>
        /// Sets the number of <paramref name="times"/> that the transition (in total, across all of its source states) is expected to be invoked.
        /// </summary>
        /// <param name="times">The expected <see cref="Moq.Times"/>.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>See <see cref="IHttpMockScenarioTransition.Times(Moq.Times)"/>.</remarks>
        public MockHttpClientScenarioTransition Times(Times times) => Configure(() => { ExpectedTimes = times; _request.Times(times); });

        /// <summary>
        /// Sets the source state(s) in which the transition's request is matched; replaces any previously specified source states.
        /// </summary>
        /// <param name="states">One or more source states.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition From(params HttpMockState[] states) => Configure(() => _from = states ?? throw new ArgumentNullException(nameof(states)));

        /// <summary>
        /// Sets the source state(s) in which the transition's request is matched; an alias of <see cref="From(HttpMockState[])"/>.
        /// </summary>
        /// <param name="states">One or more source states.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition In(params HttpMockState[] states) => From(states);

        /// <summary>
        /// Sets the destination state the scenario moves to once the transition's request is matched; where not specified the transition is state-preserving.
        /// </summary>
        /// <param name="state">The destination state; use <see cref="HttpMockState.Initial"/> to explicitly reset the scenario.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition To(HttpMockState state) => Configure(() => _to = state);

        /// <summary>
        /// Indicates that the request query string must contain the parameter <paramref name="name"/> with the specified <paramref name="value"/>; may be specified multiple times, where all must match.
        /// </summary>
        /// <param name="name">The (unencoded) query parameter name; matched exactly (case-sensitive).</param>
        /// <param name="value">The (unencoded) query parameter value; matched exactly (case-sensitive) against the URL-decoded request value(s).</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>See <see cref="IHttpMockRequest.WithQuery(string, string)"/> for the matching semantics.</remarks>
        public MockHttpClientScenarioTransition WithQuery(string name, string value) => Configure(() => _request.WithQuery(name, value));

        /// <summary>
        /// Indicates that the request must have a non-empty body, regardless of its content.
        /// </summary>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithAnyBody() => Configure(() => _request.WithAnyBody());

        /// <summary>
        /// Indicates that the request must have no body; i.e. the content is absent or zero-length (also the default where no body matcher is specified).
        /// </summary>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithNoBody() => Configure(() => _request.WithNoBody());

        /// <summary>
        /// Provides the expected request body as <paramref name="text"/> (<see cref="System.Net.Mime.MediaTypeNames.Text.Plain"/>).
        /// </summary>
        /// <param name="text">The exact body text to match.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithBody(string text) => Configure(() => _request.WithBody(text));

        /// <summary>
        /// Provides the expected request <paramref name="body"/> with a custom <paramref name="mediaType"/>.
        /// </summary>
        /// <param name="body">The exact body text to match.</param>
        /// <param name="mediaType">The media type of the request.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithBody(string body, string mediaType) => Configure(() => _request.WithBody(body, mediaType));

        /// <summary>
        /// Provides the expected request body with the <paramref name="value"/> to be serialized as JSON (see <see cref="MockHttpClientRequest.WithJsonBody{T}(T, string[])"/>).
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value that will be converted to JSON.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithJsonBody<T>(T value, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBody(value, pathsToIgnore));

        /// <summary>
        /// Provides the expected request body with the <paramref name="json"/> content (see <see cref="MockHttpClientRequest.WithJsonBody(string, string[])"/>).
        /// </summary>
        /// <param name="json">The JSON content.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithJsonBody([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBody(json, pathsToIgnore));

        /// <summary>
        /// Provides the expected request body as a partial JSON pattern; unlisted object properties and trailing array elements are permitted.
        /// </summary>
        /// <param name="json">The JSON pattern.</param>
        /// <param name="pathsToIgnore">The paths to remove from the pattern before matching.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithJsonBodyPartial([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBodyPartial(json, pathsToIgnore));

        /// <summary>
        /// Provides the expected request body as a partial JSON pattern; unlisted object properties and trailing array elements are permitted.
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value that will be converted to JSON.</param>
        /// <param name="pathsToIgnore">The paths to remove from the pattern before matching.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithJsonBodyPartial<T>(T value, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBodyPartial(value, pathsToIgnore));

        /// <summary>
        /// Provides the expected request body using the JSON formatted embedded resource as the content.
        /// </summary>
        /// <typeparam name="TAssembly">The <see cref="Type"/> used to infer <see cref="Assembly"/> that contains the embedded resource.</typeparam>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name).</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientScenarioTransition WithJsonResourceBody<TAssembly>(string resourceName, params string[] pathsToIgnore) => Configure(() => _request.WithJsonResourceBody(resourceName, typeof(TAssembly).Assembly, pathsToIgnore));

        /// <summary>
        /// Verifies the transition was invoked (in total, across all of its source states) the expected number of times; defaults to at least once where <see cref="Times"/> was not specified.
        /// </summary>
        /// <exception cref="MockHttpClientException">Thrown when the actual invocation count does not satisfy the expectation.</exception>
        public void Verify()
        {
            if (!_applied)
                throw new InvalidOperationException("The scenario transition has not been applied; it can only be verified once its scenario has been applied.");

            _request.Verify();
        }

        /// <summary>
        /// Repeatedly verifies (see <see cref="Verify"/>) the transition until satisfied, or the <paramref name="timeout"/> elapses.
        /// </summary>
        /// <param name="timeout">The (finite) maximum time to wait.</param>
        /// <param name="interval">The polling interval; defaults to 250 milliseconds.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <remarks>See <see cref="IHttpMockedRequest.VerifyEventuallyAsync(TimeSpan, TimeSpan?, CancellationToken)"/>.</remarks>
        public Task VerifyEventuallyAsync(TimeSpan timeout, TimeSpan? interval = null, CancellationToken cancellationToken = default) => HttpMockScenarioSupport.VerifyEventuallyAsync(this, timeout, interval, cancellationToken);

        /// <summary>
        /// Applies the transition to the owning <paramref name="scenario"/> (a single Moq setup gated on the scenario's current state being one of the source states).
        /// </summary>
        internal void Apply(MockHttpClientScenario scenario)
        {
            _request.Rule.Responses = null;
            _request.Rule.Response = _response;
            _request.ScenarioGate = new MockHttpClientScenarioGate(scenario, _from.Distinct().ToArray(), _to);
            _request.MockResponse();
            _applied = true;
        }

        /// <summary>
        /// Performs the configuration <paramref name="action"/> where not yet applied.
        /// </summary>
        private MockHttpClientScenarioTransition Configure(Action action)
        {
            if (_applied)
                throw new InvalidOperationException("The scenario transition has already been applied and can no longer be changed.");

            action();
            return this;
        }

        /// <inheritdoc/>
        public override string ToString() => _request.ToString();

        #region IHttpMockScenarioTransition

        /// <inheritdoc/>
        IHttpMockResponseSequenceItem IHttpMockScenarioTransition.Respond => Respond;

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.Named(string name) => Named(name);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.Times(Times times) => Times(times);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithQuery(string name, string value) => WithQuery(name, value);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithAnyBody() => WithAnyBody();

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithNoBody() => WithNoBody();

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithBody(string body, string mediaType) => WithBody(body, mediaType);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithJsonBody(string json, params string[] pathsToIgnore) => WithJsonBody(json, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithJsonBody<T>(T value, params string[] pathsToIgnore) => WithJsonBody(value, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithJsonBodyPartial(string json, params string[] pathsToIgnore) => WithJsonBodyPartial(json, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.WithJsonBodyPartial<T>(T value, params string[] pathsToIgnore) => WithJsonBodyPartial(value, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.From(params HttpMockState[] states) => From(states);

        /// <inheritdoc/>
        IHttpMockScenarioTransition IHttpMockScenarioTransition.To(HttpMockState state) => To(state);

        /// <inheritdoc/>
        Task IHttpMockedRequest.VerifyAsync(CancellationToken cancellationToken)
        {
            Verify();
            return Task.CompletedTask;
        }

        #endregion
    }
}
