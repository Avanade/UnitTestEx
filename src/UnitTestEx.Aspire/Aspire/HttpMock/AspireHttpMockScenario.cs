// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnitTestEx.Mocking;
using WireMock.Admin.Requests;
using WireMock.Client;

namespace UnitTestEx.Aspire.HttpMock
{
    /// <summary>
    /// Represents an applied Tier 2/3 (WireMock.Net) stateful scenario (see <see cref="AspireHttpMockClient.ScenarioAsync(string, Action{AspireHttpMockScenarioBuilder}, CancellationToken)"/>).
    /// </summary>
    /// <remarks>The scenario state is owned by the out-of-process WireMock.Net server; <see cref="GetStateAsync"/> reads it via the admin API (WireMock.Net's <c>null</c> state is
    /// <see cref="HttpMockState.Initial"/>). WireMock.Net does not update a scenario's state atomically across concurrent requests, so do not rely on a scenario as a concurrency control.</remarks>
    public sealed class AspireHttpMockScenario : IHttpMockScenario
    {
        private readonly IWireMockAdminApi _adminApi;
        private readonly IReadOnlyList<(string? Name, AspireHttpMockedRequest Request, bool HasExpectation)> _transitions;

        /// <summary>
        /// Initializes a new instance of the <see cref="AspireHttpMockScenario"/> class.
        /// </summary>
        /// <param name="name">The scenario name.</param>
        /// <param name="adminApi">The <see cref="IWireMockAdminApi"/>.</param>
        /// <param name="transitions">The applied transitions (name, verifiable request across all of its mappings, and whether an explicit expectation was specified).</param>
        internal AspireHttpMockScenario(string name, IWireMockAdminApi adminApi, IReadOnlyList<(string? Name, AspireHttpMockedRequest Request, bool HasExpectation)> transitions)
        {
            Name = name;
            _adminApi = adminApi;
            _transitions = transitions;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>
        /// Gets the applied transitions, in declaration order, each verifiable in total across all of its source-state mappings (see <see cref="AspireHttpMockedRequest.MappingIds"/>).
        /// </summary>
        public IReadOnlyList<AspireHttpMockedRequest> Transitions => [.. _transitions.Select(t => t.Request)];

        /// <summary>
        /// Gets the scenario's current state from the WireMock.Net server.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The current <see cref="HttpMockState"/>; <see cref="HttpMockState.Initial"/> where not yet started (or reset).</returns>
        /// <exception cref="InvalidOperationException">Thrown where the scenario is no longer registered on the server (e.g. removed by <see cref="AspireHttpMockClient.ResetAsync"/>).</exception>
        public async Task<HttpMockState> GetStateAsync(CancellationToken cancellationToken = default)
        {
            var scenarios = await _adminApi.GetScenariosAsync(cancellationToken).ConfigureAwait(false);
            var scenario = scenarios?.FirstOrDefault(s => string.Equals(s.Name, Name, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"Scenario '{Name}' is not registered on the WireMock.Net server; it may have been removed (e.g. by {nameof(AspireHttpMockClient)}.{nameof(AspireHttpMockClient.ResetAsync)}).");

            return string.IsNullOrEmpty(scenario.NextState) ? HttpMockState.Initial : HttpMockState.Named(scenario.NextState);
        }

        /// <inheritdoc/>
        /// <remarks>On timeout, makes a brief, best-effort lookup of recent unmatched requests in the shared WireMock.Net journal. These entries are not correlated to this scenario.</remarks>
        public Task WaitForStateAsync(HttpMockState state, TimeSpan timeout, TimeSpan? interval = null, CancellationToken cancellationToken = default)
            => HttpMockScenarioSupport.WaitForStateAsync(Name, GetStateAsync, state, timeout, interval, cancellationToken, GetTimeoutDetailsAsync);

        /// <summary>
        /// Summarizes up to three recent unmatched requests without including URLs, query values, headers or bodies.
        /// </summary>
        private async Task<string?> GetTimeoutDetailsAsync(CancellationToken cancellationToken)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(1));

            try
            {
                var entries = await _adminApi.GetRequestsAsync(cts.Token).WaitAsync(cts.Token).ConfigureAwait(false);
                var lines = entries?.Where(e => e.MappingGuid is null && e.Request is { Path: { } path } && !path.StartsWith("/__admin", StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Request!).OrderByDescending(r => r.DateTime).Take(3).Select(FormatUnmatchedRequest).ToArray();

                return lines is { Length: > 0 }
                    ? $"Recent unmatched WireMock.Net requests (not correlated to this scenario):{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", lines)}"
                    : null;
            }
            catch (Exception)
            {
                // The journal is optional; keep the original timeout even if the admin endpoint fails.
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }

        /// <summary>
        /// Formats only the method, path and up to five query parameter names.
        /// </summary>
        private static string FormatUnmatchedRequest(LogRequestModel request)
        {
            var query = request.Query is { Count: > 0 } parameters
                ? $" (query names: {string.Join(", ", parameters.Keys.OrderBy(name => name, StringComparer.Ordinal).Take(5).Select(name => FormatJournalField(name, 40)))}{(parameters.Count > 5 ? ", ..." : string.Empty)})"
                : string.Empty;
            return $"{FormatJournalField(request.Method, 16)} {FormatJournalField(request.Path, 120)}{query}";
        }

        /// <summary>
        /// Keeps journal fields short and on a single line.
        /// </summary>
        private static string FormatJournalField(string value, int maxLength)
            => string.Concat(value.Take(maxLength).Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c)) + (value.Length > maxLength ? "..." : string.Empty);

        /// <summary>
        /// Resets this scenario (only) back to its <see cref="HttpMockState.Initial"/> state; its mappings and the recorded request log are retained.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        public async Task ResetAsync(CancellationToken cancellationToken = default) => _ = await _adminApi.ResetScenarioAsync(Name, cancellationToken).ConfigureAwait(false);

        /// <summary>
        /// Gets the named transition (see <see cref="AspireHttpMockScenarioTransition.Named(string)"/>) for individual verification, in total across all of its source-state mappings.
        /// </summary>
        /// <param name="name">The transition name.</param>
        /// <returns>The <see cref="AspireHttpMockedRequest"/>; verification defaults to at least once where <see cref="AspireHttpMockScenarioTransition.Times"/> was not specified.</returns>
        /// <exception cref="ArgumentException">Thrown where the named transition does not exist.</exception>
        public AspireHttpMockedRequest Transition(string name)
        {
            foreach (var t in _transitions)
            {
                if (string.Equals(t.Name, name, StringComparison.Ordinal))
                    return t.Request;
            }

            throw new ArgumentException($"Scenario '{Name}' has no transition named '{name}'.", nameof(name));
        }

        /// <inheritdoc/>
        public async Task VerifyAsync(CancellationToken cancellationToken = default)
        {
            foreach (var t in _transitions.Where(t => t.HasExpectation))
                await t.Request.VerifyAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        IHttpMockedRequest IHttpMockScenario.Transition(string name) => Transition(name);
    }
}
