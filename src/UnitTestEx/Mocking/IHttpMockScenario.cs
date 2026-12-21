// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Threading;
using System.Threading.Tasks;
using UnitTestEx.Mocking;

namespace UnitTestEx
{
    /// <summary>
    /// Represents an applied, stateful HTTP mock scenario (see <see cref="IHttpMockClient.ScenarioAsync(string, Action{IHttpMockScenarioBuilder}, CancellationToken)"/>) - e.g. a payment that is
    /// authorized and then captured or voided - whose current state can be observed, awaited, reset and verified.
    /// </summary>
    /// <remarks>Common to both Tier 1's <see cref="MockHttpClientScenario"/> and Tier 2/3's <c>AspireHttpMockScenario</c>, allowing shared test-authoring code to drive a scenario regardless
    /// of which tier applied it.</remarks>
    public interface IHttpMockScenario
    {
        /// <summary>
        /// Gets the scenario name.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Gets the scenario's current state.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <returns>The current <see cref="HttpMockState"/>; <see cref="HttpMockState.Initial"/> where not yet started (or reset).</returns>
        Task<HttpMockState> GetStateAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Waits (polling <see cref="GetStateAsync"/>) until the scenario reaches the specified <paramref name="state"/>.
        /// </summary>
        /// <param name="state">The expected state.</param>
        /// <param name="timeout">The (finite) maximum time to wait.</param>
        /// <param name="interval">The polling interval; defaults to 250 milliseconds.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <exception cref="MockHttpClientException">Thrown where the <paramref name="state"/> is not reached within the <paramref name="timeout"/>; the message includes the last observed state.</exception>
        Task WaitForStateAsync(HttpMockState state, TimeSpan timeout, TimeSpan? interval = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Resets this scenario (only) back to its <see cref="HttpMockState.Initial"/> state; its rules and the recorded invocations are retained.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        Task ResetAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets the named transition (see <see cref="IHttpMockScenarioTransition.Named(string)"/>) for individual verification, in total across all of its source states.
        /// </summary>
        /// <param name="name">The transition name.</param>
        /// <returns>The <see cref="IHttpMockedRequest"/>; verification defaults to at least once where <see cref="IHttpMockScenarioTransition.Times"/> was not specified.</returns>
        /// <exception cref="ArgumentException">Thrown where the named transition does not exist.</exception>
        IHttpMockedRequest Transition(string name);

        /// <summary>
        /// Verifies every transition that specified an explicit <see cref="IHttpMockScenarioTransition.Times"/> expectation; transitions without one are not verified.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <exception cref="MockHttpClientException">Thrown when an expectation is not satisfied.</exception>
        Task VerifyAsync(CancellationToken cancellationToken = default);
    }
}
