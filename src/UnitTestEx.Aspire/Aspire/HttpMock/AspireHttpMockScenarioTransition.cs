// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using UnitTestEx.Mocking;
using WireMock.Admin.Mappings;

namespace UnitTestEx.Aspire.HttpMock
{
    /// <summary>
    /// Represents a single request/response transition within a Tier 2/3 <see cref="AspireHttpMockScenario"/>.
    /// </summary>
    /// <remarks>The request matchers delegate to (and have the same semantics as) <see cref="AspireHttpMockRequest"/>'s. Each source state fans out to its own WireMock.Net mapping, with
    /// <c>WhenStateIs</c> set to the source state and <c>SetStateTo</c> to the destination state - which, where <see cref="To(HttpMockState)"/> is not specified, is the source state itself
    /// (state-preserving); WireMock.Net otherwise resets a scenario whenever a matched mapping has no <c>SetStateTo</c>. See <see cref="IHttpMockScenarioTransition"/> for the state semantics.</remarks>
    public sealed class AspireHttpMockScenarioTransition : IHttpMockScenarioTransition
    {
        private readonly AspireHttpMockRequest _request;
        private readonly ResponseModel _response = new();
        private readonly string _display;
        private HttpMockState[] _from = [];
        private HttpMockState? _to;
        private bool _applied;

        /// <summary>
        /// Initializes a new instance of the <see cref="AspireHttpMockScenarioTransition"/> class.
        /// </summary>
        /// <param name="client">The owning <see cref="AspireHttpMockClient"/>.</param>
        /// <param name="method">The <see cref="HttpMethod"/> to match; where not specified any method will match.</param>
        /// <param name="requestUri">The relative request URI (path) to match.</param>
        internal AspireHttpMockScenarioTransition(AspireHttpMockClient client, HttpMethod? method, string? requestUri)
        {
            _request = new AspireHttpMockRequest(client, method, requestUri);
            Respond = new AspireHttpMockResponseSequenceItem(_response);
            _display = $"{method?.Method ?? "ANY"} {_request.Rule.Path ?? "*"}";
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
        /// Gets the tier-neutral descriptor used for validation; the rule key is the serialized WireMock.Net request matcher.
        /// </summary>
        internal HttpMockScenarioTransitionDescriptor Descriptor => new(Name, _request, matcher => matcher is AspireHttpMockRequest other && _request.HasSameMatcher(other), Name is null ? $"'{_display}'" : $"'{Name}' ({_display})", _from, _to);

        /// <summary>
        /// Gets the <see cref="AspireHttpMockResponseSequenceItem"/> to (synchronously) configure the transition's response.
        /// </summary>
        /// <remarks>Where not configured, the response is an empty <see cref="System.Net.HttpStatusCode.OK"/>.</remarks>
        public AspireHttpMockResponseSequenceItem Respond { get; }

        /// <summary>
        /// Names the transition so that it can be verified individually via <see cref="AspireHttpMockScenario.Transition(string)"/>.
        /// </summary>
        /// <param name="name">The unique (within the scenario) transition name.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition Named(string name) => Configure(() => Name = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A transition name must not be null, empty or whitespace.", nameof(name)) : name);

        /// <summary>
        /// Sets the number of <paramref name="times"/> that the transition (in total, across all of its source states) is expected to be invoked.
        /// </summary>
        /// <param name="times">The expected <see cref="Moq.Times"/>.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>See <see cref="IHttpMockScenarioTransition.Times(Moq.Times)"/>.</remarks>
        public AspireHttpMockScenarioTransition Times(Times times) => Configure(() => ExpectedTimes = times);

        /// <summary>
        /// Sets the source state(s) in which the transition's request is matched; replaces any previously specified source states.
        /// </summary>
        /// <param name="states">One or more source states; each fans out to its own WireMock.Net mapping.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition From(params HttpMockState[] states) => Configure(() => _from = states ?? throw new ArgumentNullException(nameof(states)));

        /// <summary>
        /// Sets the source state(s) in which the transition's request is matched; an alias of <see cref="From(HttpMockState[])"/>.
        /// </summary>
        /// <param name="states">One or more source states; each fans out to its own WireMock.Net mapping.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition In(params HttpMockState[] states) => From(states);

        /// <summary>
        /// Sets the destination state the scenario moves to once the transition's request is matched; where not specified the transition is state-preserving.
        /// </summary>
        /// <param name="state">The destination state; use <see cref="HttpMockState.Initial"/> to explicitly reset the scenario.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition To(HttpMockState state) => Configure(() => _to = state);

        /// <summary>
        /// Indicates that the request query string must contain the parameter <paramref name="name"/> with the specified <paramref name="value"/> (see <see cref="AspireHttpMockRequest.WithQuery(string, string)"/>).
        /// </summary>
        /// <param name="name">The (unencoded) query parameter name; matched exactly (case-sensitive).</param>
        /// <param name="value">The (unencoded) query parameter value; matched exactly (case-sensitive) against the URL-decoded request value(s).</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithQuery(string name, string value) => Configure(() => _request.WithQuery(name, value));

        /// <summary>
        /// Indicates that the request must have a non-empty body, regardless of its content (see <see cref="AspireHttpMockRequest.WithAnyBody"/>).
        /// </summary>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithAnyBody() => Configure(() => _request.WithAnyBody());

        /// <summary>
        /// Indicates that the request must have no body (see <see cref="AspireHttpMockRequest.WithNoBody"/>).
        /// </summary>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithNoBody() => Configure(() => _request.WithNoBody());

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="text"/> exactly (see <see cref="AspireHttpMockRequest.WithBody(string)"/>).
        /// </summary>
        /// <param name="text">The exact body text to match.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithBody(string text) => Configure(() => _request.WithBody(text));

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="text"/> exactly, with the specified <paramref name="mediaType"/> (see <see cref="AspireHttpMockRequest.WithBody(string, string)"/>).
        /// </summary>
        /// <param name="text">The exact body text to match.</param>
        /// <param name="mediaType">The media type of the request.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithBody(string text, string mediaType) => Configure(() => _request.WithBody(text, mediaType));

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="json"/> (see <see cref="AspireHttpMockRequest.WithJsonBody(string, string[])"/>).
        /// </summary>
        /// <param name="json">The JSON body to match.</param>
        /// <param name="pathsToIgnore">The simple property paths to exclude from the match pattern (switches to WireMock.Net's partial match).</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonBody([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBody(json, pathsToIgnore));

        /// <summary>
        /// Indicates that the request body must match the JSON serialized representation of the specified <paramref name="value"/> (see <see cref="AspireHttpMockRequest.WithJsonBody{T}(T, string[])"/>).
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value to serialize and match.</param>
        /// <param name="pathsToIgnore">The simple property paths to exclude from the match pattern (switches to WireMock.Net's partial match).</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonBody<T>(T value, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBody(value, pathsToIgnore));

        /// <summary>
        /// Indicates that the request body must contain the specified JSON values while permitting additional object properties and trailing array elements.
        /// </summary>
        /// <param name="json">The JSON body pattern.</param>
        /// <param name="pathsToIgnore">The simple property paths to remove from the pattern before matching.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonBodyPartial([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBodyPartial(json, pathsToIgnore));

        /// <summary>
        /// Indicates that the request body must contain the JSON serialized values of the specified <paramref name="value"/> while permitting additional object properties and trailing array elements.
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value to serialize as the JSON body pattern.</param>
        /// <param name="pathsToIgnore">The simple property paths to remove from the pattern before matching.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonBodyPartial<T>(T value, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBodyPartial(value, pathsToIgnore));

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="json"/> using UnitTestEx's own <see cref="Json.JsonElementComparer"/> (see <see cref="AspireHttpMockRequest.WithJsonBodyUsingUnitTestExComparer(string, string[])"/>).
        /// </summary>
        /// <param name="json">The JSON body to match.</param>
        /// <param name="pathsToIgnore">The simple property paths to exclude from the match.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonBodyUsingUnitTestExComparer([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBodyUsingUnitTestExComparer(json, pathsToIgnore));

        /// <summary>
        /// Indicates that the request body must match the JSON serialized representation of the specified <paramref name="value"/> using UnitTestEx's own <see cref="Json.JsonElementComparer"/>
        /// (see <see cref="AspireHttpMockRequest.WithJsonBodyUsingUnitTestExComparer{T}(T, string[])"/>).
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value to serialize and match.</param>
        /// <param name="pathsToIgnore">The simple property paths to exclude from the match.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonBodyUsingUnitTestExComparer<T>(T value, params string[] pathsToIgnore) => Configure(() => _request.WithJsonBodyUsingUnitTestExComparer(value, pathsToIgnore));

        /// <summary>
        /// Indicates that the request body must match the JSON formatted embedded resource content (see <see cref="AspireHttpMockRequest.WithJsonResourceBody{TAssembly}(string, string[])"/>).
        /// </summary>
        /// <typeparam name="TAssembly">The <see cref="Type"/> used to infer <see cref="System.Reflection.Assembly"/> that contains the embedded resource.</typeparam>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name).</param>
        /// <param name="pathsToIgnore">The simple property paths to exclude from the match pattern.</param>
        /// <returns>The <see cref="AspireHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        public AspireHttpMockScenarioTransition WithJsonResourceBody<TAssembly>(string resourceName, params string[] pathsToIgnore) => Configure(() => _request.WithJsonResourceBody<TAssembly>(resourceName, pathsToIgnore));

        /// <summary>
        /// Creates the WireMock.Net mappings for the transition (one per distinct source state), each with a new unique identifier, and marks the transition as applied.
        /// </summary>
        /// <param name="scenario">The scenario name.</param>
        /// <returns>The mappings to post.</returns>
        internal IReadOnlyList<MappingModel> CreateMappings(string scenario)
        {
            _applied = true;
            return [.. _from.Distinct().Select(from => new MappingModel
            {
                Guid = Guid.NewGuid(),
                Title = $"{scenario}: {(Name is null ? _display : $"{Name} ({_display})")} [{from} -> {HttpMockScenarioSupport.GetDestination(from, _to)}]",
                Request = _request.Rule,
                Response = _response,
                Scenario = scenario,
                WhenStateIs = from.Name,
                SetStateTo = HttpMockScenarioSupport.GetDestination(from, _to).Name
            })];
        }

        /// <summary>
        /// Performs the configuration <paramref name="action"/> where not yet applied.
        /// </summary>
        private AspireHttpMockScenarioTransition Configure(Action action)
        {
            if (_applied)
                throw new InvalidOperationException("The scenario transition has already been applied and can no longer be changed.");

            action();
            return this;
        }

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

        #endregion
    }
}
