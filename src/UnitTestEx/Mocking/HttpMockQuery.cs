// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Provides the tier-neutral (internal) query parameter validation and matching, parsing the query string consistently with WireMock.Net so that both tiers match identically.
    /// </summary>
    internal static class HttpMockQuery
    {
        /// <summary>
        /// Gets the query parameter separators (consistent with WireMock.Net's default multiple-value support).
        /// </summary>
        private static readonly string[] _separators = ["&", ";"];

        /// <summary>
        /// Validates the query parameter <paramref name="name"/> and <paramref name="value"/>, and that the <paramref name="requestUri"/> does not already specify a query string.
        /// </summary>
        internal static (string Name, string Value) Validate(string? requestUri, string name, string value)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A query parameter name must not be null or empty.", nameof(name));

            ArgumentNullException.ThrowIfNull(value);
            if (value.Contains(','))
                throw new ArgumentException("A query parameter value must not contain a comma; comma-separated values are matched as multiple values, so match each value separately.", nameof(value));

            if (requestUri is not null && requestUri.Contains('?'))
                throw new InvalidOperationException("A query parameter matcher cannot be used where the request URI already specifies a query string; specify the query parameters using WithQuery only.");

            return (name, value);
        }

        /// <summary>
        /// Indicates whether the <paramref name="query"/> string satisfies all of the specified <paramref name="parameters"/>.
        /// </summary>
        internal static bool Matches(string? query, IReadOnlyCollection<(string Name, string Value)> parameters)
        {
            if (parameters.Count == 0)
                return true;

            var actual = Parse(query);
            return parameters.All(p => actual.TryGetValue(p.Name, out var values) && values.Contains(p.Value, StringComparer.Ordinal));
        }

        /// <summary>
        /// Parses the <paramref name="query"/> string into its (literal) names and (URL-decoded) values; values are split on commas.
        /// </summary>
        private static Dictionary<string, List<string>> Parse(string? query)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(query))
                return result;

            foreach (var parameter in query.TrimStart('?').Split(_separators, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = parameter.Split(['='], 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                    continue;

                if (!result.TryGetValue(parts[0], out var values))
                    result.Add(parts[0], values = []);

                if (parts.Length > 1)
                    values.AddRange(parts[1].Split([','], StringSplitOptions.RemoveEmptyEntries).Select(v => WebUtility.UrlDecode(v)));
                else if (parameter.Contains('='))
                    values.Add(string.Empty);
            }

            return result;
        }

        /// <summary>
        /// Formats the <paramref name="parameters"/> as a (display-only) query string.
        /// </summary>
        internal static string ToDisplay(IReadOnlyCollection<(string Name, string Value)> parameters) => parameters.Count == 0 ? string.Empty : $"?{string.Join("&", parameters.Select(p => $"{p.Name}={p.Value}"))}";
    }
}
