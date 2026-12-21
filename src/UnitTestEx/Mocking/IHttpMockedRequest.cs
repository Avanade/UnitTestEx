// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Represents a stubbed request/response mapping that has been applied and can be verified after the fact.
    /// </summary>
    /// <remarks>Common to both the in-process, Moq-based <see cref="MockHttpClientRequest"/> (Tier 1) and the out-of-process, WireMock.Net-based <c>AspireHttpMockedRequest</c> (Tier 2/3),
    /// allowing shared test-authoring code to verify a stubbed mapping regardless of which tier applied it.</remarks>
    public interface IHttpMockedRequest
    {
        /// <summary>
        /// Verifies the stubbed request was invoked the expected number of times.
        /// </summary>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <exception cref="MockHttpClientException">Thrown when the actual invocation count does not satisfy the expectation.</exception>
        Task VerifyAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Repeatedly verifies (see <see cref="VerifyAsync(CancellationToken)"/>) the stubbed request until the expected number of invocations is satisfied, or the <paramref name="timeout"/> elapses;
        /// intended for asynchronous flows where the request is made some time after the action under test.
        /// </summary>
        /// <param name="timeout">The (finite) maximum time to wait.</param>
        /// <param name="interval">The polling interval; defaults to 250 milliseconds.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <exception cref="MockHttpClientException">Thrown where not satisfied within the <paramref name="timeout"/> (including the last verification failure), or immediately where the invocation
        /// count already exceeds the expected maximum (it can never subsequently be satisfied).</exception>
        /// <remarks>This verifies a sampled count: it returns as soon as the expectation is first met and does not prove that it remains true afterwards - for example an expectation of
        /// <see cref="Moq.Times.Never()"/> is satisfied immediately, rather than observed over a window of time.</remarks>
        Task VerifyEventuallyAsync(TimeSpan timeout, TimeSpan? interval = null, CancellationToken cancellationToken = default) => HttpMockScenarioSupport.VerifyEventuallyAsync(this, timeout, interval, cancellationToken);
    }
}
