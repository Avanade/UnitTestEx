// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Moq;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Mime;
using System.Reflection;
using UnitTestEx.Mocking;

namespace UnitTestEx
{
    /// <summary>
    /// Represents a single request/response transition within a stateful <see cref="IHttpMockScenario"/>: the request to match, the source state(s) it is valid in, the state to move to, and the response.
    /// </summary>
    /// <remarks>Common to both Tier 1's <see cref="MockHttpClientScenarioTransition"/> and Tier 2/3's <c>AspireHttpMockScenarioTransition</c>. The request matchers mirror
    /// <see cref="IHttpMockRequest"/> (with the same tier-specific semantics) but return the transition itself, as nothing is applied until the whole scenario has been declared.
    /// <para>A transition must declare its source state(s) via <see cref="From(HttpMockState[])"/> (or its <see cref="In(HttpMockState[])"/> alias); it fans out to one matching rule per
    /// source state. Where <see cref="To(HttpMockState)"/> is not specified the transition is <b>state-preserving</b> - each source state stays as is - so reads and idempotent replays can never
    /// accidentally reset the scenario. Returning to the initial state must be explicit: <c>To(HttpMockState.Initial)</c>.</para></remarks>
    public interface IHttpMockScenarioTransition
    {
        /// <summary>
        /// Names the transition so that it can be verified individually via <see cref="IHttpMockScenario.Transition(string)"/>.
        /// </summary>
        /// <param name="name">The unique (within the scenario) transition name.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition Named(string name);

        /// <summary>
        /// Sets the number of <paramref name="times"/> that the transition (in total, across all of its source states) is expected to be invoked.
        /// </summary>
        /// <param name="times">The expected <see cref="Moq.Times"/>.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>A transition with an explicit expectation is verified by <see cref="IHttpMockScenario.VerifyAsync"/>; one without is not (a scenario typically declares alternative paths,
        /// e.g. capture <i>or</i> void), although <see cref="IHttpMockScenario.Transition(string)"/> verification will default to at least once.</remarks>
        IHttpMockScenarioTransition Times(Times times);

        /// <summary>
        /// Indicates that the request query string must contain the parameter <paramref name="name"/> with the specified <paramref name="value"/>; may be specified multiple times, where all must match.
        /// </summary>
        /// <param name="name">The (unencoded) query parameter name; matched exactly (case-sensitive).</param>
        /// <param name="value">The (unencoded) query parameter value; matched exactly (case-sensitive) against the URL-decoded request value(s).</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>See <see cref="IHttpMockRequest.WithQuery(string, string)"/> for the matching semantics. The built-in HTTP mock tiers support this matcher; other implementations may not.</remarks>
        IHttpMockScenarioTransition WithQuery(string name, string value) => throw new NotSupportedException("This IHttpMockScenarioTransition implementation does not support query parameter matching.");

        /// <summary>
        /// Indicates that the request must have a non-empty body, regardless of its content.
        /// </summary>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithAnyBody();

        /// <summary>
        /// Indicates that the request must have no body; i.e. the content is absent or zero-length.
        /// </summary>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithNoBody();

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="body"/> exactly, with the specified <paramref name="mediaType"/>.
        /// </summary>
        /// <param name="body">The exact body text to match.</param>
        /// <param name="mediaType">The media type of the request.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithBody(string body, string mediaType);

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="json"/> content (see <see cref="IHttpMockRequest.WithJsonBody(string, string[])"/> regarding tier-specific semantics).
        /// </summary>
        /// <param name="json">The JSON body to match.</param>
        /// <param name="pathsToIgnore">The paths to ignore from the comparison.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithJsonBody([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore);

        /// <summary>
        /// Indicates that the request body must match the JSON serialized representation of the specified <paramref name="value"/> (see <see cref="IHttpMockRequest.WithJsonBody{T}(T, string[])"/>).
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value to serialize and match.</param>
        /// <param name="pathsToIgnore">The paths to ignore from the comparison.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithJsonBody<T>(T value, params string[] pathsToIgnore);

        /// <summary>
        /// Indicates that the request body must contain the specified JSON values while permitting additional object properties and trailing array elements.
        /// </summary>
        /// <param name="json">The JSON body pattern.</param>
        /// <param name="pathsToIgnore">The paths to remove from the pattern before matching.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>The built-in HTTP mock tiers support this explicitly partial comparison; values including <c>null</c> still must match. Other implementations may not support it.</remarks>
        IHttpMockScenarioTransition WithJsonBodyPartial([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore) => throw new NotSupportedException("This IHttpMockScenarioTransition implementation does not support partial JSON matching.");

        /// <summary>
        /// Indicates that the request body must contain the JSON serialized values of the specified <paramref name="value"/> while permitting additional object properties and trailing array elements.
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value to serialize as the JSON body pattern.</param>
        /// <param name="pathsToIgnore">The paths to remove from the pattern before matching.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>The built-in HTTP mock tiers support this explicitly partial comparison; values including <c>null</c> still must match. Other implementations may not support it.</remarks>
        IHttpMockScenarioTransition WithJsonBodyPartial<T>(T value, params string[] pathsToIgnore) => throw new NotSupportedException("This IHttpMockScenarioTransition implementation does not support partial JSON matching.");

        /// <summary>
        /// Sets the source state(s) in which the transition's request is matched; replaces any previously specified source states.
        /// </summary>
        /// <param name="states">One or more source states; each fans out to its own matching rule.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition From(params HttpMockState[] states);

        /// <summary>
        /// Sets the destination state the scenario moves to once the transition's request is matched.
        /// </summary>
        /// <param name="state">The destination state; use <see cref="HttpMockState.Initial"/> to explicitly reset the scenario.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        /// <remarks>Where not specified the transition is state-preserving (each source state stays as is).</remarks>
        IHttpMockScenarioTransition To(HttpMockState state);

        /// <summary>
        /// Gets the <see cref="IHttpMockResponseSequenceItem"/> to (synchronously) configure the transition's response.
        /// </summary>
        /// <remarks>Where not configured, the response is an empty <see cref="System.Net.HttpStatusCode.OK"/>.</remarks>
        IHttpMockResponseSequenceItem Respond { get; }

        /// <summary>
        /// Sets the source state(s) in which the transition's request is matched; an alias of <see cref="From(HttpMockState[])"/> that reads naturally for a state-preserving transition (e.g. a read).
        /// </summary>
        /// <param name="states">One or more source states; each fans out to its own matching rule.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition In(params HttpMockState[] states) => From(states);

        /// <summary>
        /// Indicates that the request body must match the specified <paramref name="text"/> exactly, with a <see cref="MediaTypeNames.Text.Plain"/> media type.
        /// </summary>
        /// <param name="text">The exact body text to match.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithBody(string text) => WithBody(text, MediaTypeNames.Text.Plain);

        /// <summary>
        /// Indicates that the request body must match the JSON content of the named embedded resource.
        /// </summary>
        /// <typeparam name="TAssembly">The <see cref="Type"/> used to infer the <see cref="Assembly"/> that contains the embedded resource.</typeparam>
        /// <param name="resourceName">The embedded resource name.</param>
        /// <param name="pathsToIgnore">The paths to ignore from the comparison.</param>
        /// <returns>The <see cref="IHttpMockScenarioTransition"/> to support fluent-style method-chaining.</returns>
        IHttpMockScenarioTransition WithJsonResourceBody<TAssembly>(string resourceName, params string[] pathsToIgnore) => WithJsonBody(Resource.GetJson(resourceName, typeof(TAssembly).Assembly), pathsToIgnore);
    }
}
