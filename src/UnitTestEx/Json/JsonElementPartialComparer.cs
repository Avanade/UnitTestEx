// Copyright (c) Avanade. Licensed under the MIT License. See https://github.com/Avanade/UnitTestEx

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace UnitTestEx.Json
{
    /// <summary>
    /// Compares a JSON pattern against a JSON value using WireMock.Net partial-match semantics.
    /// </summary>
    internal static class JsonElementPartialComparer
    {
        /// <summary>
        /// Indicates whether the JSON <paramref name="actual"/> satisfies the <paramref name="pattern"/>.
        /// </summary>
        internal static bool Matches(string pattern, string actual, string[] pathsToIgnore)
        {
            using var expectedDocument = JsonDocument.Parse(pattern);
            using var actualDocument = JsonDocument.Parse(actual);
            return Matches(expectedDocument.RootElement, actualDocument.RootElement, pathsToIgnore, string.Empty);
        }

        /// <summary>
        /// Normalizes JSON text by removing insignificant whitespace and sorting object properties recursively.
        /// </summary>
        internal static string Normalize(string json)
        {
            using var document = JsonDocument.Parse(json);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
                WriteNormalized(document.RootElement, writer);

            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// Writes the <paramref name="element"/> with stable object-property ordering.
        /// </summary>
        private static void WriteNormalized(JsonElement element, Utf8JsonWriter writer)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    writer.WriteStartObject();
                    foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        writer.WritePropertyName(property.Name);
                        WriteNormalized(property.Value, writer);
                    }
                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    foreach (var item in element.EnumerateArray())
                        WriteNormalized(item, writer);
                    writer.WriteEndArray();
                    break;
                default:
                    element.WriteTo(writer);
                    break;
            }
        }

        /// <summary>
        /// Indicates whether the <paramref name="actual"/> element satisfies the <paramref name="pattern"/> element.
        /// </summary>
        private static bool Matches(JsonElement pattern, JsonElement actual, string[] pathsToIgnore, string path)
        {
            if (pattern.ValueKind != actual.ValueKind)
                return false;

            switch (pattern.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in pattern.EnumerateObject())
                    {
                        var propertyPath = string.IsNullOrEmpty(path) ? property.Name : $"{path}.{property.Name}";
                        if (ContainsPath(pathsToIgnore, propertyPath))
                            continue;

                        if (!actual.TryGetProperty(property.Name, out var actualValue) || !Matches(property.Value, actualValue, pathsToIgnore, propertyPath))
                            return false;
                    }

                    return true;

                case JsonValueKind.Array:
                    if (pattern.GetArrayLength() > actual.GetArrayLength())
                        return false;

                    for (var i = 0; i < pattern.GetArrayLength(); i++)
                    {
                        if (!Matches(pattern[i], actual[i], pathsToIgnore, path))
                            return false;
                    }

                    return true;

                case JsonValueKind.String:
                    return string.Equals(pattern.GetString(), actual.GetString(), StringComparison.Ordinal);

                case JsonValueKind.Number:
                    if (pattern.TryGetDecimal(out var expectedDecimal) && actual.TryGetDecimal(out var actualDecimal))
                        return expectedDecimal == actualDecimal;

                    if (pattern.TryGetDouble(out var expectedDouble) && actual.TryGetDouble(out var actualDouble))
                        return expectedDouble == actualDouble;

                    return string.Equals(pattern.GetRawText(), actual.GetRawText(), StringComparison.Ordinal);

                case JsonValueKind.True:
                case JsonValueKind.False:
                case JsonValueKind.Null:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Indicates whether <paramref name="pathsToIgnore"/> contains the specified property <paramref name="path"/>.
        /// </summary>
        private static bool ContainsPath(string[] pathsToIgnore, string path)
        {
            foreach (var pathToIgnore in pathsToIgnore)
                if (string.Equals(pathToIgnore, path, StringComparison.Ordinal))
                    return true;

            return false;
        }
    }
}
