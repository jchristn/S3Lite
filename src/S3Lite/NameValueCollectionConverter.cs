namespace S3Lite
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// JSON converter that writes a NameValueCollection as an object.  Reading is not supported.
    /// </summary>
    internal class NameValueCollectionConverter : JsonConverter<NameValueCollection>
    {
        /// <exception cref="NotImplementedException">Always thrown; the converter is write-only.</exception>
        public override NameValueCollection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotImplementedException();

        public override void Write(Utf8JsonWriter writer, NameValueCollection value, JsonSerializerOptions options)
        {
            Dictionary<string, string> val = value.Keys.Cast<string>()
                .ToDictionary(k => k, k => string.Join(", ", value.GetValues(k) ?? Array.Empty<string>()));
            System.Text.Json.JsonSerializer.Serialize(writer, val);
        }
    }
}
