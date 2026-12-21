// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Provides the tier-neutral (internal) support shared by the Tier 1 and Tier 2/3 stateful scenario and eventual-verification implementations, so both validate and poll identically.
    /// </summary>
    internal static class HttpMockScenarioSupport
    {
        /// <summary>
        /// Gets the default polling interval.
        /// </summary>
        internal static TimeSpan DefaultInterval { get; } = TimeSpan.FromMilliseconds(250);

        /// <summary>
        /// Validates the scenario <paramref name="name"/>.
        /// </summary>
        internal static string ValidateName(string name) => string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A scenario name must not be null, empty or whitespace.", nameof(name)) : name;

        /// <summary>
        /// Validates the declared scenario <paramref name="transitions"/> as a whole: at least one transition, every transition declares its source state(s), at least one transition moves out of the
        /// <see cref="HttpMockState.Initial"/> state into a named state (otherwise WireMock.Net never registers the scenario), transition names are unique, and no two rules share the same effective
        /// request matcher in the same source state (which would make matching ambiguous).
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown listing all validation errors.</exception>
        internal static void Validate(string name, IReadOnlyList<HttpMockScenarioTransitionDescriptor> transitions)
        {
            var errors = new List<string>();
            if (transitions.Count == 0)
                errors.Add($"At least one transition must be declared via {nameof(IHttpMockScenarioBuilder)}.{nameof(IHttpMockScenarioBuilder.Request)}.");

            foreach (var t in transitions.Where(t => t.From.Count == 0))
                errors.Add($"Transition {t.Display} must declare its source state(s) via {nameof(IHttpMockScenarioTransition.From)} (or {nameof(IHttpMockScenarioTransition.In)}).");

            if (transitions.Count > 0 && !transitions.Any(t => t.From.Contains(HttpMockState.Initial) && t.To is { IsInitial: false }))
                errors.Add($"At least one transition must move from {HttpMockState.Initial} to a named state (e.g. From(HttpMockState.Initial).To(\"started\")); the scenario otherwise never leaves its initial state and cannot be observed.");

            foreach (var g in transitions.Where(t => t.Name is not null).GroupBy(t => t.Name!, StringComparer.Ordinal).Where(g => g.Count() > 1))
                errors.Add($"Transition name '{g.Key}' is declared more than once.");

            var seen = new List<(HttpMockScenarioTransitionDescriptor Transition, HttpMockState State)>();
            foreach (var t in transitions)
            {
                foreach (var state in t.From)
                {
                    HttpMockScenarioTransitionDescriptor? other = null;
                    foreach (var item in seen)
                    {
                        if (item.State == state && t.MatchesSameRequest(item.Transition.RuleMatcher))
                        {
                            other = item.Transition;
                            break;
                        }
                    }

                    if (other is not null)
                        errors.Add($"Transition {t.Display} is ambiguous: an identical request is already declared from state {state}{(ReferenceEquals(other, t) ? " within the same transition" : $" by transition {other.Display}")}.");
                    else
                        seen.Add((t, state));
                }
            }

            if (errors.Count > 0)
                throw new InvalidOperationException($"Scenario '{name}' is invalid:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors.Distinct())}");
        }

        /// <summary>
        /// Gets the effective destination state for the <paramref name="source"/> state; i.e. the declared <paramref name="to"/> where specified, otherwise the (preserved) <paramref name="source"/> itself.
        /// </summary>
        internal static HttpMockState GetDestination(HttpMockState source, HttpMockState? to) => to ?? source;

        /// <summary>
        /// Waits (polling the <paramref name="getState"/> function) until the scenario reaches the specified <paramref name="state"/>, honouring the overall <paramref name="timeout"/> even during a
        /// (potentially slow) state retrieval.
        /// </summary>
        /// <param name="name">The scenario name.</param>
        /// <param name="getState">The function that reads the current state.</param>
        /// <param name="state">The expected state.</param>
        /// <param name="timeout">The maximum time to poll for state.</param>
        /// <param name="interval">The polling interval.</param>
        /// <param name="cancellationToken">The caller's cancellation token.</param>
        /// <param name="getTimeoutDetails">An optional, best-effort diagnostic lookup after the state wait times out.</param>
        internal static async Task WaitForStateAsync(string name, Func<CancellationToken, Task<HttpMockState>> getState, HttpMockState state, TimeSpan timeout, TimeSpan? interval,
            CancellationToken cancellationToken, Func<CancellationToken, Task<string?>>? getTimeoutDetails = null)
        {
            ValidateTimings(timeout, interval);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            var sw = Stopwatch.StartNew();
            HttpMockState? last = null;

            try
            {
                while (true)
                {
                    last = await getState(cts.Token).WaitAsync(cts.Token).ConfigureAwait(false);
                    cts.Token.ThrowIfCancellationRequested();
                    if (last == state)
                        return;

                    var remaining = timeout - sw.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                        break;

                    var delay = interval ?? DefaultInterval;
                    await Task.Delay(delay < remaining ? delay : remaining, cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested && !cancellationToken.IsCancellationRequested) { }

            var message = $"Scenario '{name}' did not reach state {state} within {timeout}; the last observed state was {(last.HasValue ? last.Value.ToString() : "<not observed>")}.";
            if (getTimeoutDetails is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var details = await getTimeoutDetails(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (details is not null)
                    message += Environment.NewLine + details;
            }

            throw new MockHttpClientException(message);
        }

        /// <summary>
        /// Repeatedly verifies the <paramref name="request"/> until it is satisfied, a final (non-recoverable, e.g. over-count) failure occurs, or the <paramref name="timeout"/> elapses.
        /// </summary>
        internal static async Task VerifyEventuallyAsync(IHttpMockedRequest request, TimeSpan timeout, TimeSpan? interval, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ValidateTimings(timeout, interval);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            var sw = Stopwatch.StartNew();
            MockHttpClientException? last = null;

            try
            {
                while (true)
                {
                    try
                    {
                        await request.VerifyAsync(cts.Token).WaitAsync(cts.Token).ConfigureAwait(false);
                        cts.Token.ThrowIfCancellationRequested();
                        return;
                    }
                    catch (MockHttpClientException ex) when (!ex.IsFinal)
                    {
                        last = ex;
                    }

                    var remaining = timeout - sw.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                        break;

                    var delay = interval ?? DefaultInterval;
                    await Task.Delay(delay < remaining ? delay : remaining, cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested && !cancellationToken.IsCancellationRequested) { }

            throw last is null
                ? new MockHttpClientException($"The request verification did not complete within {timeout}.")
                : new MockHttpClientException($"The request verification was not satisfied within {timeout}: {last.Message}", last);
        }

        /// <summary>
        /// Validates that the <paramref name="timeout"/> is positive and finite, and the <paramref name="interval"/> (where specified) is positive.
        /// </summary>
        private static void ValidateTimings(TimeSpan timeout, TimeSpan? interval)
        {
            if (timeout <= TimeSpan.Zero || timeout == Timeout.InfiniteTimeSpan)
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be a positive, finite duration.");

            if (interval.HasValue && interval.Value <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval), interval, "The interval must be a positive duration.");
        }
    }

    /// <summary>
    /// Represents the tier-neutral description of a declared scenario transition used for <see cref="HttpMockScenarioSupport.Validate"/>.
    /// </summary>
    /// <param name="Name">The optional transition name.</param>
    /// <param name="RuleMatcher">The tier-specific request matcher used for ambiguity comparison.</param>
    /// <param name="MatchesSameRequest">Compares another tier-specific request matcher with this transition's matcher.</param>
    /// <param name="Display">The human-readable transition description used in validation messages.</param>
    /// <param name="From">The declared source states.</param>
    /// <param name="To">The declared destination state; <c>null</c> where state-preserving.</param>
    internal sealed record HttpMockScenarioTransitionDescriptor(string? Name, object RuleMatcher, Func<object, bool> MatchesSameRequest, string Display, IReadOnlyList<HttpMockState> From, HttpMockState? To);
}
