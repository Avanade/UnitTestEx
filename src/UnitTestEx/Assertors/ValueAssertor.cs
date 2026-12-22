// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Reflection;
using UnitTestEx.Abstractions;

namespace UnitTestEx.Assertors
{
    /// <summary>
    /// Represents the test result assert helper.
    /// </summary>
    /// <typeparam name="TValue">The result value <see cref="Type"/>.</typeparam>
    /// <param name="owner">The owning <see cref="TesterBase"/>.</param>
    /// <param name="value">The result value.</param>
    /// <param name="logs">The logs captured during execution.</param>
    /// <param name="exception">The <see cref="Exception"/> (if any).</param>
    public class ValueAssertor<TValue>(TesterBase owner, TValue value, IEnumerable<string?>? logs, Exception? exception) : AssertorBase<ValueAssertor<TValue>>(owner, logs, exception)
    {
        /// <summary>
        /// Gets the resulting value.
        /// </summary>
        public TValue Value { get; } = value;

        /// <summary>
        /// Gets the resulting value, asserting that it is not the default value for <typeparamref name="TValue"/>.
        /// </summary>
        [NotNull]
        public TValue RequiredValue
        {
            get
            {
                AssertSuccess();
                if (EqualityComparer<TValue>.Default.Equals(Value, default!))
                    Implementor.AssertFail($"Expected a non-default value; however, the value was default for '{typeof(TValue).Name}'.");

                return Value!;
            }
        }

        /// <summary>
        /// Gets the result.
        /// </summary>
        [Obsolete("The Result is being renamed to Value as this name is more obvious.")]
        public TValue Result { get; } = value;

        /// <summary>
        /// Asserts that the <see cref="Value"/> matches the <paramref name="expectedValue"/>.
        /// </summary>
        /// <param name="expectedValue">The expected value.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="ValueAssertor{TValue}"/> to support fluent-style method-chaining.</returns>
        public ValueAssertor<TValue> AssertValue(TValue? expectedValue, params string[] pathsToIgnore)
        {
            AssertSuccess();
            var cr = Owner.CreateJsonComparer().CompareValue(expectedValue, Value, pathsToIgnore);
            if (cr.HasDifferences)
                Implementor.AssertFail($"Expected and Actual values are not equal:{Environment.NewLine}{cr}");

            return this;
        }

        /// <summary>
        ///  Asserts that the <see cref="Value"/> matches the <paramref name="json"/> serialized value.
        /// </summary>
        /// <param name="json">The JSON <see cref="string"/>.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="ValueAssertor{TValue}"/> to support fluent-style method-chaining.</returns>
        public ValueAssertor<TValue> AssertJson([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore)
        {
            AssertSuccess();
            var cr = Owner.CreateJsonComparer().Compare(json, JsonSerializer.Serialize(Value), pathsToIgnore);
            if (cr.HasDifferences)
                Implementor.AssertFail($"Expected and Actual values are not equal:{Environment.NewLine}{cr}");

            return this;
        }

        /// <summary>
        /// Asserts that the <see cref="Value"/> matches the JSON serialized value from the named embedded resource.
        /// </summary>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name) that contains the expected value as serialized JSON.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="ValueAssertor{TValue}"/> to support fluent-style method-chaining.</returns>
        public ValueAssertor<TValue> AssertJsonFromResource(string resourceName, params string[] pathsToIgnore)
            => AssertJson(Resource.GetJson(resourceName, Assembly.GetCallingAssembly()), pathsToIgnore);

        /// <summary>
        /// Asserts that the <see cref="Value"/> matches the JSON serialized value from the named embedded resource.
        /// </summary>
        /// <typeparam name="TAssembly">The <see cref="Type"/> to infer the <see cref="Assembly"/> that contains the embedded resource.</typeparam>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name) that contains the expected value as serialized JSON.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The <see cref="ValueAssertor{TValue}"/> to support fluent-style method-chaining.</returns>
        public ValueAssertor<TValue> AssertJsonFromResource<TAssembly>(string resourceName, params string[] pathsToIgnore)
            => AssertJson(Resource.GetJson(resourceName, typeof(TAssembly).Assembly), pathsToIgnore);

        /// <summary>
        /// Converts the <see cref="ValueAssertor{TValue}"/> to an <see cref="ActionResultAssertor"/>.
        /// </summary>
        /// <returns>The corresponding <see cref="ActionResultAssertor"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown where the <see cref="Value"/> <see cref="Type"/> is not assignable from <see cref="IActionResult"/>.</exception>
        public ActionResultAssertor ToActionResultAssertor()
        {
            if (typeof(IActionResult).IsAssignableFrom(typeof(TValue)))
                return new ActionResultAssertor(Owner, (IActionResult)Value!, LogMessages, Exception);

            throw new InvalidOperationException($"Result Type '{typeof(TValue).Name}' must be assignable from '{nameof(IActionResult)}'");
        }

        /// <summary>
        /// Converts the <see cref="ValueAssertor{TValue}"/> to an <see cref="HttpResponseMessageAssertor"/>.
        /// </summary>
        /// <returns>The corresponding <see cref="HttpResponseMessageAssertor"/>.</returns>
        /// <param name="httpRequest">The optional requesting <see cref="HttpRequest"/> with <see cref="HttpContext"/>; otherwise, will default.</param>
        /// <exception cref="InvalidOperationException">Thrown where the <see cref="Value"/> <see cref="Type"/> is not <see cref="HttpResponseMessage"/>.</exception>
        public HttpResponseMessageAssertor ToHttpResponseMessageAssertor(HttpRequest? httpRequest = null)
        {
            if (Value != null)
            {
                if (Value is HttpResponseMessage hrm)
                    return new HttpResponseMessageAssertor(Owner, LogMessages, hrm);

                if (Value is IActionResult ar)
                    return ActionResultAssertor.ToHttpResponseMessageAssertor(Owner, ar, LogMessages, httpRequest);
                if (Value is IResult ir)
                    return HttpResultAssertor.ToHttpResponseMessageAssertor(Owner, ir, LogMessages, httpRequest);
            }

            throw new InvalidOperationException($"Result Type '{typeof(TValue).Name}' must be either a '{nameof(HttpResponseMessage)}', '{nameof(IResult)}' or '{nameof(IActionResult)}', and the value must not be null.");
        }
    }
}