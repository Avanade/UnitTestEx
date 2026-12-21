// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Represents an applied Tier 1 (in-process, Moq-based) stateful scenario (see <see cref="MockHttpClient.Scenario(string, Action{MockHttpClientScenarioBuilder})"/>).
    /// </summary>
    /// <remarks>The state is held in-memory; each transition is a single Moq setup whose request predicate additionally requires the scenario to be in one of the transition's source states,
    /// with the state advanced (atomically, under a lock) once matched. Unlike WireMock.Net (Tier 2/3), which prefers the more specific (higher scoring) mapping, Moq prefers the most recently
    /// configured matching setup; where a scenario's request also matches another (non-scenario) <see cref="MockHttpClient.Request"/>, the one configured last wins.</remarks>
    public sealed class MockHttpClientScenario : IHttpMockScenario
    {
        private readonly object _lock = new();
        private readonly IReadOnlyList<MockHttpClientScenarioTransition> _transitions;
        private HttpMockState _state;

        /// <summary>
        /// Initializes a new instance of the <see cref="MockHttpClientScenario"/> class and applies the (already validated) <paramref name="transitions"/>.
        /// </summary>
        /// <param name="name">The scenario name.</param>
        /// <param name="transitions">The declared transitions.</param>
        internal MockHttpClientScenario(string name, IReadOnlyList<MockHttpClientScenarioTransition> transitions)
        {
            Name = name;
            _transitions = transitions;
            foreach (var t in _transitions)
                t.Apply(this);
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>
        /// Gets the scenario's current state.
        /// </summary>
        public HttpMockState State
        {
            get
            {
                lock (_lock)
                {
                    return _state;
                }
            }
        }

        /// <summary>
        /// Gets the declared transitions in declaration order.
        /// </summary>
        public IReadOnlyList<MockHttpClientScenarioTransition> Transitions => _transitions;

        /// <summary>
        /// Resets the scenario back to its <see cref="HttpMockState.Initial"/> state; the recorded invocation counts are retained.
        /// </summary>
        public void Reset()
        {
            lock (_lock)
            {
                _state = HttpMockState.Initial;
            }
        }

        /// <summary>
        /// Gets the named transition (see <see cref="MockHttpClientScenarioTransition.Named(string)"/>) for individual verification.
        /// </summary>
        /// <param name="name">The transition name.</param>
        /// <returns>The <see cref="MockHttpClientScenarioTransition"/>.</returns>
        /// <exception cref="ArgumentException">Thrown where the named transition does not exist.</exception>
        public MockHttpClientScenarioTransition Transition(string name)
            => _transitions.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal)) ?? throw new ArgumentException($"Scenario '{Name}' has no transition named '{name}'.", nameof(name));

        /// <summary>
        /// Verifies every transition that specified an explicit <see cref="MockHttpClientScenarioTransition.Times"/> expectation; transitions without one are not verified.
        /// </summary>
        /// <exception cref="MockHttpClientException">Thrown when an expectation is not satisfied.</exception>
        public void Verify()
        {
            foreach (var t in _transitions.Where(t => t.ExpectedTimes.HasValue))
                t.Verify();
        }

        /// <summary>
        /// Waits until the scenario reaches the specified <paramref name="state"/>; e.g. where the requests are made by a background process.
        /// </summary>
        /// <param name="state">The expected state.</param>
        /// <param name="timeout">The (finite) maximum time to wait.</param>
        /// <param name="interval">The polling interval; defaults to 250 milliseconds.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <exception cref="MockHttpClientException">Thrown where the <paramref name="state"/> is not reached within the <paramref name="timeout"/>; the message includes the last observed state.</exception>
        public Task WaitForStateAsync(HttpMockState state, TimeSpan timeout, TimeSpan? interval = null, CancellationToken cancellationToken = default)
            => HttpMockScenarioSupport.WaitForStateAsync(Name, _ => Task.FromResult(State), state, timeout, interval, cancellationToken);

        /// <summary>
        /// Indicates whether the scenario is currently in one of the specified <paramref name="states"/>.
        /// </summary>
        internal bool IsIn(IReadOnlyList<HttpMockState> states)
        {
            lock (_lock)
            {
                return states.Contains(_state);
            }
        }

        /// <summary>
        /// Advances the scenario from one of the <paramref name="from"/> states to the <paramref name="to"/> state (or preserves the current state where <c>null</c>), re-checking the source state
        /// atomically to detect a concurrent transition that occurred between matching and advancing.
        /// </summary>
        internal void Advance(IReadOnlyList<HttpMockState> from, HttpMockState? to, MockHttpClientRequest request)
        {
            lock (_lock)
            {
                if (!from.Contains(_state))
                    throw new MockHttpClientException($"Scenario '{Name}' state changed concurrently to {_state} before the matched request could be handled (expected one of {string.Join(", ", from)}). Request: {request}");

                _state = HttpMockScenarioSupport.GetDestination(_state, to);
            }
        }

        /// <inheritdoc/>
        Task<HttpMockState> IHttpMockScenario.GetStateAsync(CancellationToken cancellationToken) => Task.FromResult(State);

        /// <inheritdoc/>
        Task IHttpMockScenario.ResetAsync(CancellationToken cancellationToken)
        {
            Reset();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        IHttpMockedRequest IHttpMockScenario.Transition(string name) => Transition(name);

        /// <inheritdoc/>
        Task IHttpMockScenario.VerifyAsync(CancellationToken cancellationToken)
        {
            Verify();
            return Task.CompletedTask;
        }
    }
}
