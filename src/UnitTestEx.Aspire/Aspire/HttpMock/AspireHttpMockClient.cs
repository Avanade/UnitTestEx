// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using UnitTestEx.Mocking;
using WireMock.Admin.Mappings;
using WireMock.Client;

namespace UnitTestEx.Aspire.HttpMock
{
    /// <summary>
    /// Provides a thin fluent wrapper over a real, out-of-process WireMock.Net server resource - typically a self-hosted, ordinary Aspire project resource (see
    /// <see cref="AspireTesterBase.HttpMock"/> remarks) - for stubbing HTTP responses from a Tier 2 (<see cref="AspireTesterBase{TAppHost, TSelf}"/>) multi-host test.
    /// </summary>
    /// <remarks>Unlike Tier 1's in-memory, purely synchronous <see cref="Mocking.MockHttpClient"/> (a Moq-based <see cref="HttpMessageHandler"/> substitution), this issues genuine HTTP requests
    /// to the WireMock.Net server's admin API (a separate OS process, potentially in a container); every stub-defining and verification method is therefore asynchronous - there is no honest way
    /// to hide that real network I/O behind a synchronous-looking API.
    /// <para>Implements the shared <see cref="IHttpMockClient"/> abstraction (see that type's remarks) so that test-authoring code can be written once against the interface and reused
    /// identically regardless of which tier applied it.</para></remarks>
    public sealed class AspireHttpMockClient : IHttpMockClient
    {
        private readonly Func<Task<IWireMockAdminApi>> _adminApiFactory;
        private readonly Func<Json.JsonElementComparerOptions> _jsonComparerOptionsFactory;

        /// <summary>
        /// Initializes a new instance of the <see cref="AspireHttpMockClient"/> class.
        /// </summary>
        /// <param name="adminApiFactory">The factory function used to (asynchronously) resolve the underlying <see cref="IWireMockAdminApi"/>.</param>
        /// <param name="jsonComparerOptionsFactory">The function used to read the owning tester's current <see cref="Json.JsonElementComparerOptions"/> (see <see cref="JsonComparerOptions"/>).</param>
        internal AspireHttpMockClient(Func<Task<IWireMockAdminApi>> adminApiFactory, Func<Json.JsonElementComparerOptions> jsonComparerOptionsFactory)
        {
            _adminApiFactory = adminApiFactory ?? throw new ArgumentNullException(nameof(adminApiFactory));
            _jsonComparerOptionsFactory = jsonComparerOptionsFactory ?? throw new ArgumentNullException(nameof(jsonComparerOptionsFactory));
        }

        /// <summary>
        /// Gets the owning tester's current <see cref="Json.JsonElementComparerOptions"/>, read live (not cached) so a later <see cref="AspireTesterBase{TAppHost, TSelf}.UseJsonComparerOptions"/>
        /// call is honoured by a subsequent <see cref="AspireHttpMockRequest.WithJsonBodyUsingUnitTestExComparer(string, string[])"/>.
        /// </summary>
        internal Json.JsonElementComparerOptions JsonComparerOptions => _jsonComparerOptionsFactory();

        /// <summary>
        /// Gets the underlying <see cref="IWireMockAdminApi"/> as an escape hatch for capabilities not covered by the fluent wrapper (e.g. proxying, response templating, gRPC/protobuf mappings).
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The <see cref="IWireMockAdminApi"/>.</returns>
        /// <remarks>Stateful scenarios are covered by <see cref="ScenarioAsync(string, Action{AspireHttpMockScenarioBuilder}, CancellationToken)"/>; to post a hand-built <see cref="MappingModel"/>
        /// while retaining verification, prefer <see cref="ApplyMappingAsync(MappingModel, Times?, CancellationToken)"/> over <see cref="IWireMockAdminApi.PostMappingAsync"/>.</remarks>
        public Task<IWireMockAdminApi> GetAdminApiAsync(CancellationToken cancellationToken = default) => _adminApiFactory();

        /// <summary>
        /// Begins configuration of a stubbed request/response mapping.
        /// </summary>
        /// <param name="method">The <see cref="HttpMethod"/> to match; where not specified any method will match.</param>
        /// <param name="requestUri">The relative request URI (path) to match (exact match); where not specified any path will match. A leading '/' is not required; where absent one is added automatically.</param>
        /// <returns>The <see cref="AspireHttpMockRequest"/> to continue the fluent-style configuration.</returns>
        public AspireHttpMockRequest Request(HttpMethod? method = null, string? requestUri = null) => new(this, method, requestUri);

        /// <inheritdoc/>
        IHttpMockRequest IHttpMockClient.Request(HttpMethod? method, string? requestUri) => Request(method, requestUri);

        /// <summary>
        /// Removes <b>all</b> previously configured mappings and clears the recorded request log on the underlying WireMock.Net server resource.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <remarks>As the underlying <see cref="global::Aspire.Hosting.DistributedApplication"/> is expensive to rebuild (see <see cref="AspireTesterBase.OnResetHost"/>), the mapped
        /// server resource's state otherwise persists across all tests sharing the same host instance; call this (e.g. from a per-test setup) to isolate each test's stubs.</remarks>
        public async Task ResetAsync(CancellationToken cancellationToken = default)
        {
            var adminApi = await GetAdminApiAsync(cancellationToken).ConfigureAwait(false);
            _ = await adminApi.ResetMappingsAsync(null, cancellationToken).ConfigureAwait(false);
            _ = await adminApi.ResetRequestsAsync(cancellationToken).ConfigureAwait(false);
            _ = await adminApi.ResetScenariosAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Posts the specified raw <paramref name="mapping"/> to the underlying WireMock.Net server resource's admin API - an escape hatch for a hand-built <see cref="MappingModel"/> that
        /// retains verification (unlike posting it directly via <see cref="GetAdminApiAsync"/>).
        /// </summary>
        /// <param name="mapping">The <see cref="MappingModel"/> to post; posted as-is (including any scenario fields), other than a unique <see cref="MappingModel.Guid"/> being assigned where not already specified.</param>
        /// <param name="expectedTimes">The number of times the request is expected to be invoked; used by <see cref="AspireHttpMockedRequest.VerifyAsync"/> (defaults to at least once).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The resulting <see cref="AspireHttpMockedRequest"/> which can be used to verify invocation after the fact.</returns>
        /// <remarks>Raw scenario mappings are <b>not</b> protected by the <see cref="ScenarioAsync(string, Action{AspireHttpMockScenarioBuilder}, CancellationToken)"/> semantics: WireMock.Net starts a scenario in
        /// the <c>null</c> state (not <c>"Started"</c>), only registers it where a mapping moves out of that state, and resets it to <c>null</c> whenever a matched mapping has no (or an empty)
        /// <c>SetStateTo</c> - so a read mapping must set <c>SetStateTo</c> to its own <c>WhenStateIs</c> to preserve the state.</remarks>
        public async Task<AspireHttpMockedRequest> ApplyMappingAsync(MappingModel mapping, Times? expectedTimes = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(mapping);
            mapping.Guid ??= Guid.NewGuid();

            var adminApi = await GetAdminApiAsync(cancellationToken).ConfigureAwait(false);
            _ = await adminApi.PostMappingAsync(mapping, cancellationToken).ConfigureAwait(false);

            return new AspireHttpMockedRequest(adminApi, [mapping.Guid.Value], expectedTimes);
        }

        /// <summary>
        /// Declares and applies a stateful WireMock.Net scenario - a set of request/response transitions between named states (e.g. a payment authorized, then captured or voided).
        /// </summary>
        /// <param name="name">The scenario name; must not already be in use by any mapping on the server (it is used for diagnostics and isolates the scenario's state, e.g. per correlation identifier).</param>
        /// <param name="configure">The action to declare the scenario transitions (see <see cref="AspireHttpMockScenarioBuilder.Request(HttpMethod?, string?)"/>).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The applied <see cref="AspireHttpMockScenario"/> to observe, await, reset and verify its state.</returns>
        /// <exception cref="InvalidOperationException">Thrown where the declaration is invalid (see <see cref="IHttpMockScenarioTransition"/>), or the scenario name is already in use.</exception>
        /// <remarks>The whole declaration is validated before anything is posted; the mappings (one per transition source state, each with a unique identifier for verification) are then posted in a
        /// single admin API call. This handles WireMock.Net's scenario gotchas: the initial state is represented by <see cref="HttpMockState.Initial"/> (WireMock.Net's <c>null</c>, not
        /// <c>"Started"</c>), and a transition without an explicit destination preserves its source state (rather than WireMock.Net's default of resetting the scenario).
        /// <para>Scenario names isolate <i>state</i>, not <i>traffic</i>: where several scenarios (or other mappings) could match the same request, distinguish them with correlating request
        /// matchers (path or body).</para></remarks>
        public async Task<AspireHttpMockScenario> ScenarioAsync(string name, Action<AspireHttpMockScenarioBuilder> configure, CancellationToken cancellationToken = default)
        {
            HttpMockScenarioSupport.ValidateName(name);
            ArgumentNullException.ThrowIfNull(configure);

            var builder = new AspireHttpMockScenarioBuilder(this);
            configure(builder);
            HttpMockScenarioSupport.Validate(name, [.. builder.Transitions.Select(t => t.Descriptor)]);

            var adminApi = await GetAdminApiAsync(cancellationToken).ConfigureAwait(false);
            var existing = await adminApi.GetMappingsAsync(cancellationToken).ConfigureAwait(false);
            if (existing is not null && existing.Any(m => string.Equals(m.Scenario, name, StringComparison.Ordinal)))
                throw new InvalidOperationException($"Scenario '{name}' is already in use by existing mapping(s) on the WireMock.Net server; use a unique scenario name (e.g. include a correlation identifier) or {nameof(ResetAsync)} first.");

            var transitions = new List<(string? Name, AspireHttpMockedRequest Request, bool HasExpectation)>(builder.Transitions.Count);
            var mappings = new List<MappingModel>();
            foreach (var t in builder.Transitions)
            {
                var tm = t.CreateMappings(name);
                mappings.AddRange(tm);
                transitions.Add((t.Name, new AspireHttpMockedRequest(adminApi, [.. tm.Select(m => m.Guid!.Value)], t.ExpectedTimes), t.ExpectedTimes.HasValue));
            }

            _ = await adminApi.PostMappingsAsync(mappings, cancellationToken).ConfigureAwait(false);
            return new AspireHttpMockScenario(name, adminApi, transitions);
        }

        /// <summary>
        /// Declares and applies a stateful WireMock.Net scenario with a unique, generated name; see <see cref="ScenarioAsync(string, Action{AspireHttpMockScenarioBuilder}, CancellationToken)"/>.
        /// </summary>
        /// <param name="configure">The action to declare the scenario transitions.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The applied <see cref="AspireHttpMockScenario"/>.</returns>
        public Task<AspireHttpMockScenario> ScenarioAsync(Action<AspireHttpMockScenarioBuilder> configure, CancellationToken cancellationToken = default) => ScenarioAsync($"scenario-{Guid.NewGuid():N}", configure, cancellationToken);

        /// <inheritdoc/>
        async Task<IHttpMockScenario> IHttpMockClient.ScenarioAsync(string name, Action<IHttpMockScenarioBuilder> configure, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(configure);
            return await ScenarioAsync(name, b => configure(b), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Indicates whether the WireMock.Net server has recorded (in its request log) a request for the specified <paramref name="method"/> and <paramref name="path"/>, optionally containing the
        /// specified body text - regardless of whether the request was matched by a mapping.
        /// </summary>
        /// <param name="method">The <see cref="HttpMethod"/>; where <c>null</c> any method matches.</param>
        /// <param name="path">The exact request path, compared (ordinally) against WireMock.Net's recorded <i>decoded</i> request path (e.g. <c>/a b</c> for <c>/a%20b</c>), excluding the query
        /// string. A leading '/' is not required; where absent one is added automatically.</param>
        /// <param name="bodyContains">The optional text that the request body must contain (ordinal comparison).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns><c>true</c> where at least one matching request has been recorded; otherwise, <c>false</c>.</returns>
        /// <remarks>This is a point-in-time check of the server's request log (which is shared by all tests using the same resource, and capped by WireMock.Net's <c>MaxRequestLogCount</c>
        /// setting where configured); use with <see cref="Abstractions.TesterBaseCore.EventuallyAsync{T}"/> for asynchronous flows.</remarks>
        public async Task<bool> ReceivedAsync(HttpMethod? method, string path, string? bodyContains = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(path);
            var normalized = path.Length > 0 && path[0] == '/' ? path : $"/{path}";

            var adminApi = await GetAdminApiAsync(cancellationToken).ConfigureAwait(false);
            var entries = await adminApi.GetRequestsAsync(cancellationToken).ConfigureAwait(false);
            return entries is not null && entries.Any(e => e.Request is not null
                && string.Equals(e.Request.Path, normalized, StringComparison.Ordinal)
                && (method is null || string.Equals(e.Request.Method, method.Method, StringComparison.OrdinalIgnoreCase))
                && (bodyContains is null || (GetBody(e.Request)?.Contains(bodyContains, StringComparison.Ordinal) ?? false)));
        }

        /// <summary>
        /// Asserts that every request recorded in the WireMock.Net server's request log was matched by a mapping; i.e. there were no unexpected (unstubbed) requests.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <exception cref="MockHttpClientException">Thrown listing each unmatched request (with its closest partial match, where any).</exception>
        /// <remarks>A request is unmatched where its log entry has no matched mapping identifier - regardless of the response status (a stubbed <c>404</c> is still a match). Admin API requests
        /// are not recorded in the request log. The log is shared by all tests using the same resource, so isolate each test (e.g. <see cref="ResetAsync"/> in a per-test setup); a catch-all
        /// fallback mapping makes this assertion meaningless, as every request then matches.</remarks>
        public async Task AssertNoUnmatchedRequestsAsync(CancellationToken cancellationToken = default)
        {
            var adminApi = await GetAdminApiAsync(cancellationToken).ConfigureAwait(false);
            var entries = await adminApi.GetRequestsAsync(cancellationToken).ConfigureAwait(false);
            var unmatched = entries?.Where(e => e.MappingGuid is null && !(e.Request?.Path?.StartsWith("/__admin", StringComparison.OrdinalIgnoreCase) ?? false)).ToList() ?? [];
            if (unmatched.Count == 0)
                return;

            var lines = unmatched.Select(e => $"{e.Request?.Method} {e.Request?.Url ?? e.Request?.Path}{(e.PartialMappingGuid is null ? string.Empty : $" (closest mapping: {e.PartialMappingTitle ?? e.PartialMappingGuid.ToString()})")}");
            throw new MockHttpClientException($"There were {unmatched.Count} unmatched request(s) recorded by the WireMock.Net server:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", lines)}");
        }

        /// <summary>
        /// Gets the recorded request body as text; WireMock.Net records a JSON body as both text and parsed JSON.
        /// </summary>
        private static string? GetBody(WireMock.Admin.Requests.LogRequestModel request) => request.Body ?? request.BodyAsJson?.ToString();

        /// <summary>
        /// Posts the specified sequence of <paramref name="mappings"/> (chained together via a shared WireMock.Net Scenario/state) to the underlying WireMock.Net server resource's admin API.
        /// </summary>
        /// <param name="mappings">The ordered <see cref="MappingModel"/>s to post; all but the last are one per response in the sequence, with the last being the "exhausted" guard mapping
        /// (see <see cref="AspireHttpMockResponse.WithSequenceAsync"/>).</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The resulting <see cref="AspireHttpMockedRequest"/> which can be used to verify invocation (exactly once per configured response) after the fact.</returns>
        internal async Task<AspireHttpMockedRequest> ApplySequenceAsync(IReadOnlyList<MappingModel> mappings, CancellationToken cancellationToken)
        {
            var adminApi = await GetAdminApiAsync(cancellationToken).ConfigureAwait(false);
            var mappingIds = new List<Guid>(mappings.Count);

            foreach (var mapping in mappings)
            {
                mapping.Guid ??= Guid.NewGuid();
                mappingIds.Add(mapping.Guid.Value);
            }

            // Posted in a single admin API call so a request cannot observe a partially-applied sequence.
            _ = await adminApi.PostMappingsAsync([.. mappings], cancellationToken).ConfigureAwait(false);

            // The last posted mapping is the "exhausted" guard; the rest are the actual per-response mappings.
            var exhaustedMappingId = mappingIds[^1];
            var responseMappingIds = mappingIds.GetRange(0, mappingIds.Count - 1);

            return AspireHttpMockedRequest.ForSequence(adminApi, responseMappingIds, exhaustedMappingId);
        }
    }
}
