// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System.Collections.Generic;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Restricts a Tier 1 scenario transition's <see cref="MockHttpClientRequest"/> to its source state(s), and advances the owning <see cref="MockHttpClientScenario"/> once matched.
    /// </summary>
    /// <param name="scenario">The owning <see cref="MockHttpClientScenario"/>.</param>
    /// <param name="from">The source states.</param>
    /// <param name="to">The destination state; <c>null</c> where state-preserving.</param>
    internal sealed class MockHttpClientScenarioGate(MockHttpClientScenario scenario, IReadOnlyList<HttpMockState> from, HttpMockState? to)
    {
        /// <summary>
        /// Indicates whether the scenario is currently in one of the source states (i.e. the request may match).
        /// </summary>
        internal bool CanMatch => scenario.IsIn(from);

        /// <summary>
        /// Advances the scenario to the destination state (atomically re-checking the source state).
        /// </summary>
        internal void Advance(MockHttpClientRequest request) => scenario.Advance(from, to, request);
    }
}
