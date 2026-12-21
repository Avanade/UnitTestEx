// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Represents the state of a stateful <see cref="IHttpMockScenario"/>; either the <see cref="Initial"/> (start) state, or a named state.
    /// </summary>
    /// <remarks>The <see cref="Initial"/> state is the state every scenario starts in (and returns to after a reset); it is deliberately <i>not</i> a name - WireMock.Net (Tier 2/3) represents it as
    /// <c>null</c> (there is no Java WireMock-style <c>"Started"</c> state), and Tier 1 mirrors that. A named state is implicitly converted from a <see cref="string"/>, which must not be
    /// <c>null</c>, empty or whitespace (WireMock.Net would otherwise silently treat it as the initial state). Named states are compared ordinally (case-sensitive).
    /// <para>The <c>default</c> value is <see cref="Initial"/>.</para></remarks>
    public readonly struct HttpMockState : IEquatable<HttpMockState>
    {
        /// <summary>
        /// Initializes a new named <see cref="HttpMockState"/>.
        /// </summary>
        private HttpMockState(string name) => Name = name;

        /// <summary>
        /// Gets the <see cref="Initial"/> (start) state that every scenario begins in.
        /// </summary>
        public static HttpMockState Initial => default;

        /// <summary>
        /// Gets the state name; <c>null</c> where <see cref="IsInitial"/>.
        /// </summary>
        public string? Name { get; }

        /// <summary>
        /// Indicates whether this is the <see cref="Initial"/> state.
        /// </summary>
        public bool IsInitial => Name is null;

        /// <summary>
        /// Creates a named <see cref="HttpMockState"/>.
        /// </summary>
        /// <param name="name">The state name.</param>
        /// <returns>The named <see cref="HttpMockState"/>.</returns>
        /// <exception cref="ArgumentException">Thrown where the <paramref name="name"/> is <c>null</c>, empty or whitespace.</exception>
        public static HttpMockState Named(string name) => string.IsNullOrWhiteSpace(name)
            ? throw new ArgumentException($"A scenario state name must not be null, empty or whitespace; use {nameof(HttpMockState)}.{nameof(Initial)} to represent the initial state.", nameof(name))
            : new HttpMockState(name);

        /// <summary>
        /// Implicitly converts the <paramref name="name"/> to a named <see cref="HttpMockState"/> (see <see cref="Named(string)"/>).
        /// </summary>
        /// <param name="name">The state name.</param>
        public static implicit operator HttpMockState(string name) => Named(name);

        /// <summary>
        /// Indicates whether the two states are equal.
        /// </summary>
        /// <param name="left">The left state.</param>
        /// <param name="right">The right state.</param>
        /// <returns><c>true</c> where equal; otherwise, <c>false</c>.</returns>
        public static bool operator ==(HttpMockState left, HttpMockState right) => left.Equals(right);

        /// <summary>
        /// Indicates whether the two states are not equal.
        /// </summary>
        /// <param name="left">The left state.</param>
        /// <param name="right">The right state.</param>
        /// <returns><c>true</c> where not equal; otherwise, <c>false</c>.</returns>
        public static bool operator !=(HttpMockState left, HttpMockState right) => !left.Equals(right);

        /// <inheritdoc/>
        public bool Equals(HttpMockState other) => string.Equals(Name, other.Name, StringComparison.Ordinal);

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is HttpMockState other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Name is null ? 0 : StringComparer.Ordinal.GetHashCode(Name);

        /// <inheritdoc/>
        public override string ToString() => Name is null ? $"<{nameof(Initial)}>" : $"'{Name}'";
    }
}
