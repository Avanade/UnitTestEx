// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using Moq;
using Moq.Protected;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mime;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnitTestEx.Abstractions;
using UnitTestEx.Json;

namespace UnitTestEx.Mocking
{
    /// <summary>
    /// Provides the <see cref="HttpRequestMessage"/> configuration for mocking.
    /// </summary>
    public sealed class MockHttpClientRequest : IHttpMockRequest, IHttpMockedRequest
    {
        private readonly MockHttpClient _client;
        private readonly HttpMethod _method;
        private readonly string? _requestUri;
        private bool _anyContent;
        private object? _content;
        private string? _mediaType;
        private string[] _pathsToIgnore = [];
        private bool _partialJson;
        private bool _traceRequestComparisons = false;
        private readonly List<(string Name, string Value)> _query = [];

        /// <summary>
        /// Gets the static <see cref="System.Random"/> instance.
        /// </summary>
        internal static Random Random { get; } = new Random();

        /// <summary>
        /// Initializes a new instance of the <see cref="MockHttpClientRequest"/> class.
        /// </summary>
        /// <param name="client">The <see cref="MockHttpClient"/>.</param>
        /// <param name="method">The <see cref="HttpMethod"/>.</param>
        /// <param name="requestUri">The string that represents the request <see cref="Uri"/>.</param>
        internal MockHttpClientRequest(MockHttpClient client, HttpMethod method, string? requestUri)
        {
            _client = client;
            _method = method ?? throw new ArgumentNullException(nameof(method));
            _requestUri = requestUri;

            Rule = new MockHttpClientRequestRule();
            Rule.Response = new MockHttpClientResponse(this, Rule);
            Implementor = _client.Factory.Implementor;
        }

        /// <summary>
        /// Gets the <see cref="TestFrameworkImplementor"/>.
        /// </summary>
        internal TestFrameworkImplementor Implementor { get; }

        /// <summary>
        /// Gets the singular <see cref="MockHttpClientRequestRule"/>.
        /// </summary>
        internal MockHttpClientRequestRule Rule { get; }

        /// <summary>
        /// Gets the <see cref="IJsonSerializer"/>.
        /// </summary>
        internal IJsonSerializer JsonSerializer => _client.Factory.JsonSerializer;

        /// <summary>
        /// Gets the <see cref="JsonElementComparerOptions"/>.
        /// </summary>
        internal JsonElementComparerOptions JsonComparerOptions => _client.Factory.JsonComparerOptions;

        /// <summary>
        /// Indicates that the <see cref="MockHttpClientRequest"/> mock has been completed; in that a corresponding response has been provided.
        /// </summary>
        /// <remarks>It is possible to create a <see cref="MockHttpClientRequest"/> without specifying a response which is considered a non-complete state; a corresponding <see cref="MockHttpClientException"/> will be thrown by 
        /// <see cref="Verify"/> if in this state.</remarks>
        public bool IsMockComplete { get; private set; }

        /// <summary>
        /// Gets or sets the optional <see cref="MockHttpClientScenarioGate"/> that restricts matching to the owning scenario's source state(s) and advances its state once matched.
        /// </summary>
        internal MockHttpClientScenarioGate? ScenarioGate { get; set; }

        /// <summary>
        /// Indicates whether the specified <paramref name="other"/> request has an equivalent effective matcher, accounting for JSON options and ignored paths.
        /// </summary>
        internal bool HasSameMatcher(MockHttpClientRequest other)
        {
            if (_method != other._method || !string.Equals(_requestUri, other._requestUri, StringComparison.Ordinal) || _anyContent != other._anyContent
                || !string.Equals(_mediaType, other._mediaType, StringComparison.InvariantCultureIgnoreCase) || _partialJson != other._partialJson
                || !new HashSet<(string, string)>(_query).SetEquals(other._query))
                return false;

            if (_anyContent || _mediaType is null)
                return true;

            if (!TesterBase.JsonMediaTypeNames.Contains(_mediaType.ToLowerInvariant()))
                return string.Equals(ContentToString(), other.ContentToString(), StringComparison.Ordinal);

            var options = JsonComparerOptions.Clone();
            options.JsonSerializer ??= JsonSerializer;
            var pathComparer = options.PathComparer;
            if (!new HashSet<string>(_pathsToIgnore, pathComparer).SetEquals(other._pathsToIgnore))
                return false;

            var left = GetJsonPattern();
            var right = other.GetJsonPattern();
            if (_partialJson)
                return JsonElementPartialComparer.Matches(left, right, _pathsToIgnore) && JsonElementPartialComparer.Matches(right, left, _pathsToIgnore);

            return new JsonElementComparer(options).Compare(left, right, _pathsToIgnore).AreEqual;
        }

        /// <summary>
        /// Gets the configured JSON request pattern as text.
        /// </summary>
        private string GetJsonPattern() => _content is string content ? content : JsonSerializer.Serialize(_content);

        /// <summary>
        /// Mocks the response for rule.
        /// </summary>
        internal void MockResponse()
        {
            // Either Setup or SetupSequence based on rule configuration.
            if (Rule.Responses == null)
            {
                var m = _client.MessageHandler.Protected()
                    .Setup<Task<HttpResponseMessage>>("SendAsync",
                        ItExpr.Is<HttpRequestMessage>(x => RequestPredicate(x)),
                        ItExpr.IsAny<CancellationToken>())
                    .Returns((HttpRequestMessage req, CancellationToken ct) =>
                    {
                        ScenarioGate?.Advance(this);
                        return CreateResponseAsync(req, Rule.Response!, ct);
                    });
            }
            else
            {
                var mseq = _client.MessageHandler.Protected()
                    .Setup<Task<HttpResponseMessage>>("SendAsync",
                        ItExpr.Is<HttpRequestMessage>(x => RequestPredicate(x)),
                        ItExpr.IsAny<CancellationToken>())
                    .Returns((HttpRequestMessage req, CancellationToken ct) =>
                    {
                        if (Rule.ResponsesIndex >= Rule.Responses.Count)
                            throw new MockHttpClientException($"There were {Rule.Responses.Count} responses configured for the Sequence and these responses have been exhausted; i.e. an unexpected additional invocation has occured. Request: {ToString()}");

                        return CreateResponseAsync(req, Rule.Responses[Rule.ResponsesIndex++], ct);
                    });
            }

            // Mark as mock complete.
            IsMockComplete = true;

            // Reset counts and indices.
            Rule.Response?.Count = 0;
            Rule.ResponsesIndex = 0;
            Rule.Responses?.ForEach(x => x.Count = 0);
        }

        /// <summary>
        /// Create the <see cref="HttpResponseMessage"/> from the <see cref="MockHttpClientResponse"/>.
        /// </summary>
        private static async Task<HttpResponseMessage> CreateResponseAsync(HttpRequestMessage request, MockHttpClientResponse response, CancellationToken ct)
        {
            response.Count++;

            var httpResponse = new HttpResponseMessage(response.StatusCode) { RequestMessage = request };
            if (response.Content != null)
            {
                // Load into buffer to ensure content is available for multiple reads (internal only).
#if NET9_0_OR_GREATER
                await response.Content.LoadIntoBufferAsync(ct).ConfigureAwait(false);
#else
                await response.Content.LoadIntoBufferAsync().ConfigureAwait(false);
#endif

                // Copy content for the response vs. trying to reuse the same instance which may have already been read by the caller and therefore not available for the next call.
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                httpResponse.Content = new ByteArrayContent(bytes);

                // Copy across the content headers (e.g. Content-Type) to the new content instance.
                foreach (var h in response.Content.Headers)
                {
                    httpResponse.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
                }
            }

            if (!response.HttpHeaders.IsEmpty)
            {
                foreach (var header in response.HttpHeaders)
                {
                    httpResponse.Headers.Add(header.Key, header.Value);
                }
            }

            await response.ExecuteDelayAsync(ct).ConfigureAwait(false);

            response.ResponseAction?.Invoke(httpResponse);
            return httpResponse;
        }

        /// <summary>
        /// Check the request and content for a match.
        /// </summary>
        private bool RequestPredicate(HttpRequestMessage request)
        {
            if (ScenarioGate is not null && !ScenarioGate.CanMatch)
                return false;

            if (request.Method != _method)
                return false;

            // Where query parameters are specified the path is matched without the query string, and the query parameters are matched independently (order-agnostic).
            var requestUri = request.RequestUri!;
            var uri = new Uri(_requestUri ?? string.Empty, UriKind.RelativeOrAbsolute);
            if (_query.Count > 0)
            {
                if (!HttpMockQuery.Matches(requestUri.Query, _query))
                    return false;

                if (uri.IsAbsoluteUri)
                {
                    if (_client.IsBaseAddressSpecified && requestUri.GetLeftPart(UriPartial.Path) != uri.GetLeftPart(UriPartial.Path))
                        return false;

                    if (!_client.IsBaseAddressSpecified && !WebUtility.UrlDecode(requestUri.AbsolutePath).EndsWith(WebUtility.UrlDecode(uri.AbsolutePath)))
                        return false;
                }
                else if (!WebUtility.UrlDecode(requestUri.AbsolutePath).EndsWith(WebUtility.UrlDecode(uri.OriginalString)))
                    return false;
            }
            else if (uri.IsAbsoluteUri)
            {
                if (_client.IsBaseAddressSpecified && requestUri != uri)
                    return false;

                if (!_client.IsBaseAddressSpecified && !WebUtility.UrlDecode(requestUri.PathAndQuery).EndsWith(WebUtility.UrlDecode(uri.PathAndQuery)))
                    return false;
            }
            else if (!WebUtility.UrlDecode(requestUri.PathAndQuery).EndsWith(WebUtility.UrlDecode(uri.OriginalString)))
                return false;

            if (_anyContent)
                return !IsEmptyContent(request.Content);

            if (_mediaType == null)
                return IsEmptyContent(request.Content);

            if (request?.Content == null)
                return false;

            if (string.Compare(_mediaType, request.Content?.Headers?.ContentType?.MediaType, StringComparison.InvariantCultureIgnoreCase) != 0)
                return false;

            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();

            if (TesterBase.JsonMediaTypeNames.Contains(_mediaType.ToLowerInvariant()))
            {
                try
                {
                    var content = GetJsonPattern();
                    if (_partialJson)
                        return JsonElementPartialComparer.Matches(content, body, _pathsToIgnore);

                    var options = JsonComparerOptions.Clone();
                    options.JsonSerializer ??= JsonSerializer;
                    var jcr = new JsonElementComparer(options).Compare(content, body, _pathsToIgnore);
                    if (jcr.HasDifferences && _traceRequestComparisons)
                        Implementor.WriteLine($"UnitTestEx > Mismatched HTTP request {request.Method} {request.RequestUri} mocked vs actual trace comparison differences:{Environment.NewLine}{jcr}");

                    return jcr.AreEqual;
                }
                catch
                {
                    return false;
                }
            }
            else
                 return body == _content?.ToString();
        }

        /// <summary>
        /// Indicates whether the <paramref name="content"/> is absent or zero-length; these are indistinguishable on the wire (both send <c>Content-Length: 0</c>), so are treated identically to be consistent with Aspire.
        /// </summary>
        private static bool IsEmptyContent(HttpContent? content)
        {
            if (content is null)
                return true;

            if (content.Headers.ContentLength is long length)
                return length == 0;

            return content.ReadAsByteArrayAsync().GetAwaiter().GetResult().Length == 0;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            var hc = _client.GetHttpClient();
            return $"<{_client.Name}> {_method} {(hc.BaseAddress == null ? _requestUri : new Uri(hc.BaseAddress!, _requestUri))}{HttpMockQuery.ToDisplay(_query)} {ContentToString()} {(_mediaType == null ? string.Empty : $"({_mediaType})")}";
        }

        /// <summary>
        /// Convert the content to a string.
        /// </summary>
        private string? ContentToString()
        {
            if (_anyContent)
                return "'Any content'";

            if (_content == null)
                return "'No content'";

            if (!string.IsNullOrEmpty(_mediaType) && TesterBase.JsonMediaTypeNames.Contains(_mediaType.ToLowerInvariant()) && _content is not string)
                return JsonSerializer.Serialize(_content);

            return _content.ToString();
        }

        /// <summary>
        /// Reset to initial state; ensure consistency to allow reuse of the same <see cref="MockHttpClientRequest"/> instance.
        /// </summary>
        private void Reset()
        {
            IsMockComplete = false;
            _anyContent = false;
            _content = null;
            _mediaType = null;
            _pathsToIgnore = [];
            _partialJson = false;
            _traceRequestComparisons = false;

            Rule.Reset();
            Rule.Response = new MockHttpClientResponse(this, Rule);
        }

        /// <summary>
        /// Indicates that the request must have a non-empty body, regardless of its content.
        /// </summary>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithAnyBody()
        {
            Reset();
            _anyContent = true;
            _mediaType = MediaTypeNames.Text.Plain;
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Indicates that the request must have no body; i.e. the content is absent or zero-length.
        /// </summary>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        /// <remarks>This is also the default where no body is configured (i.e. <see cref="Respond"/> is used directly).</remarks>
        public MockHttpClientRequestBody WithNoBody()
        {
            Reset();
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Provides the expected request body as <paramref name="text"/> <see cref="StringContent"/> (<see cref="MediaTypeNames.Text.Plain"/>).
        /// </summary>
        /// <param name="text">The text that represents the <see cref="StringContent"/>.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithBody(string text)
        {
            Reset();
            _content = text;
            _mediaType = MediaTypeNames.Text.Plain; 
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Provides the expected request body as <paramref name="body"/> <see cref="StringContent"/> with custom <paramref name="mediaType"/>.
        /// </summary>
        /// <param name="body">The text that represents the <see cref="StringContent"/>.</param>
        /// <param name="mediaType">The media type of the request.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithBody(string body, string mediaType)
        {
            Reset();
            _content = body;
            _mediaType = mediaType;
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Provides the expected request body with the <paramref name="value"/> to be serialized as JSON (<see cref="MediaTypeNames.Application.Json"/>).
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value that will be converted to JSON.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithJsonBody<T>(T value, params string[] pathsToIgnore)
        {
            Reset();
            _content = value;
            _mediaType = MediaTypeNames.Application.Json;
            _pathsToIgnore = pathsToIgnore;
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Provides the expected request body with the <paramref name="json"/> content (<see cref="MediaTypeNames.Application.Json"/>).
        /// </summary>
        /// <param name="json">The <see cref="MediaTypeNames.Application.Json"/> content.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithJsonBody([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore)
        {
            Reset();

            try
            {
                _ = JsonSerializer.Deserialize(json);
                _content = json;
                _mediaType = MediaTypeNames.Application.Json;
                _pathsToIgnore = pathsToIgnore;
                return new MockHttpClientRequestBody(Rule);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"JSON is not considered valid: {ex.Message}");
            }
        }

        /// <summary>
        /// Provides the expected request body as a partial JSON pattern; unlisted object properties and trailing array elements are permitted.
        /// </summary>
        /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
        /// <param name="value">The value that will be converted to JSON.</param>
        /// <param name="pathsToIgnore">The paths to remove from the pattern before matching.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithJsonBodyPartial<T>(T value, params string[] pathsToIgnore)
        {
            Reset();
            _content = value;
            _mediaType = MediaTypeNames.Application.Json;
            _pathsToIgnore = pathsToIgnore ?? [];
            _partialJson = true;
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Provides the expected request body as a partial JSON pattern; unlisted object properties and trailing array elements are permitted.
        /// </summary>
        /// <param name="json">The JSON pattern.</param>
        /// <param name="pathsToIgnore">The paths to remove from the pattern before matching.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithJsonBodyPartial([StringSyntax(StringSyntaxAttribute.Json)] string json, params string[] pathsToIgnore)
        {
            Reset();

            try
            {
                _ = JsonSerializer.Deserialize(json);
                _content = json;
                _mediaType = MediaTypeNames.Application.Json;
                _pathsToIgnore = pathsToIgnore ?? [];
                _partialJson = true;
                return new MockHttpClientRequestBody(Rule);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"JSON is not considered valid: {ex.Message}");
            }
        }

        /// <summary>
        /// Provides the expected request body using the JSON formatted embedded resource as the content (<see cref="MediaTypeNames.Application.Json"/>).
        /// </summary>
        /// <typeparam name="TAssembly">The <see cref="Type"/> used to infer <see cref="Assembly"/> that contains the embedded resource.</typeparam>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name).</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithJsonResourceBody<TAssembly>(string resourceName, params string[] pathsToIgnore) => WithJsonResourceBody(resourceName, typeof(TAssembly).Assembly, pathsToIgnore);

        /// <summary>
        /// Provides the expected request body using the JSON formatted embedded resource as the content (<see cref="MediaTypeNames.Application.Json"/>).
        /// </summary>
        /// <param name="resourceName">The embedded resource name (matches to the end of the fully qualified resource name).</param>
        /// <param name="assembly">The <see cref="Assembly"/> that contains the embedded resource; defaults to <see cref="Assembly.GetCallingAssembly"/>.</param>
        /// <param name="pathsToIgnore">The JSON paths to ignore from the comparison.</param>
        /// <returns>The resulting <see cref="MockHttpClientRequestBody"/> to <see cref="MockHttpClientRequestBody.Respond"/> accordingly.</returns>
        public MockHttpClientRequestBody WithJsonResourceBody(string resourceName, Assembly? assembly = null, params string[] pathsToIgnore)
        {
            Reset();
            _content = Resource.GetJson(resourceName, assembly ?? Assembly.GetCallingAssembly());
            _pathsToIgnore = pathsToIgnore;
            _mediaType = MediaTypeNames.Application.Json;
            return new MockHttpClientRequestBody(Rule);
        }

        /// <summary>
        /// Sets the JSON paths to ignore from the comparison.
        /// </summary>
        internal MockHttpClientRequest WithPathsToIgnore(params string[] pathsToIgnore)
        {
            _pathsToIgnore = pathsToIgnore;
            return this;
        }

        /// <summary>
        /// Sets the number of <paramref name="times"/> that the request can be invoked.
        /// </summary>
        /// <param name="times"></param>
        /// <returns>The <see cref="MockHttpClientRequest"/> to support fluent-style method-chaining.</returns>
        /// <remarks>Where not set it will automatically verify that it is called at least once (see <see cref="Moq.Language.IVerifies.Verifiable()"/>).
        /// <para>Each time this is invoked it will override the previously set value.</para></remarks>
        public MockHttpClientRequest Times(Times times)
        {
            Rule.Times = times;
            return this;
        }

        /// <summary>
        /// Indicates that the request query string must contain the parameter <paramref name="name"/> with the specified <paramref name="value"/>; may be specified multiple times, where all must match.
        /// </summary>
        /// <param name="name">The (unencoded) query parameter name; matched exactly (case-sensitive) against the request's literal parameter name.</param>
        /// <param name="value">The (unencoded) query parameter value; matched exactly (case-sensitive) against the URL-decoded request value(s).</param>
        /// <returns>The <see cref="MockHttpClientRequest"/> to support fluent-style method-chaining.</returns>
        /// <remarks>See <see cref="IHttpMockRequest.WithQuery(string, string)"/> for the matching semantics; these are consistent with the Aspire (WireMock.Net) tier.</remarks>
        public MockHttpClientRequest WithQuery(string name, string value)
        {
            var parameter = HttpMockQuery.Validate(_requestUri, name, value);
            if (!_query.Contains(parameter))
                _query.Add(parameter);

            return this;
        }

        /// <summary>
        /// Indicates whether the request content comparison differences should be trace logged to aid in debugging/troubleshooting.
        /// </summary>
        /// <returns>The <see cref="MockHttpClientRequest"/> to support fluent-style method-chaining.</returns>
        public MockHttpClientRequest TraceRequestComparisons()
        {
            _traceRequestComparisons = true;
            return this;
        }

        /// <summary>
        /// Verifies the request is <see cref="IsMockComplete">complete</see> and was invoked the specified number of <see cref="Times"/> (where specified).
        /// </summary>
        /// <exception cref="MockHttpClientException">Thrown when <see cref="IsMockComplete"/> is <c>false</c>; i.e the configuration is not complete.</exception>
        public void Verify()
        {
            if (!IsMockComplete)
                throw new MockHttpClientException($"The request mock is not completed; the {nameof(MockHttpClientRequest)}.{nameof(IsMockComplete)} must be true for mocking to be verified.");

            if (Rule.Responses == null)
            {
                var times = Rule.Times ?? Moq.Times.AtLeastOnce();
                times.Deconstruct(out var from, out var to);
                if (Rule.Response!.Count < from || Rule.Response!.Count > to)
                    throw new MockHttpClientException($"The request was invoked {Rule.Response!.Count} times; expected {times}. Request: {ToString()}") { IsFinal = Rule.Response!.Count > to };
            }
            else if (Rule.Responses.Sum(x => x.Count) != Rule.Responses.Count)
                throw new MockHttpClientException($"There were {Rule.Responses.Count} response(s) configured for the Sequence and only {Rule.Responses.Sum(x => x.Count)} response(s) invoked. Request: {ToString()}");
        }

        /// <summary>
        /// Repeatedly verifies (see <see cref="Verify"/>) the request until satisfied, or the <paramref name="timeout"/> elapses; intended for asynchronous flows (e.g. a background service) where the
        /// request is made some time after the action under test.
        /// </summary>
        /// <param name="timeout">The (finite) maximum time to wait.</param>
        /// <param name="interval">The polling interval; defaults to 250 milliseconds.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
        /// <remarks>See <see cref="IHttpMockedRequest.VerifyEventuallyAsync(TimeSpan, TimeSpan?, CancellationToken)"/>.</remarks>
        public Task VerifyEventuallyAsync(TimeSpan timeout, TimeSpan? interval = null, CancellationToken cancellationToken = default) => HttpMockScenarioSupport.VerifyEventuallyAsync(this, timeout, interval, cancellationToken);

        /// <summary>
        /// Gets the <see cref="MockHttpClientResponse"/>.
        /// </summary>
        public MockHttpClientResponse Respond => Rule.Response!;

        /// <inheritdoc/>
        IHttpMockRequest IHttpMockRequest.Times(Times times) => Times(times);

        /// <inheritdoc/>
        IHttpMockRequest IHttpMockRequest.WithQuery(string name, string value) => WithQuery(name, value);

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithAnyBody() => WithAnyBody();

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithNoBody() => WithNoBody();

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithBody(string body, string mediaType) => WithBody(body, mediaType);

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithJsonBody<T>(T value, params string[] pathsToIgnore) => WithJsonBody(value, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithJsonBody(string json, params string[] pathsToIgnore) => WithJsonBody(json, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithJsonBodyPartial<T>(T value, params string[] pathsToIgnore) => WithJsonBodyPartial(value, pathsToIgnore);

        /// <inheritdoc/>
        IHttpMockRequestBody IHttpMockRequest.WithJsonBodyPartial(string json, params string[] pathsToIgnore) => WithJsonBodyPartial(json, pathsToIgnore);

        /// <inheritdoc/>
        Task IHttpMockedRequest.VerifyAsync(CancellationToken cancellationToken)
        {
            Verify();
            return Task.CompletedTask;
        }
    }
}