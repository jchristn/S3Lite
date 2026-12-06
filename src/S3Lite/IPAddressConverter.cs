namespace S3Lite
{
    using System;
    using System.Net;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// JSON converter for IPAddress values.
    /// </summary>
    internal class IPAddressConverter : JsonConverter<IPAddress>
    {
        /// <exception cref="JsonException">Thrown when the value is null.</exception>
        /// <exception cref="FormatException">Thrown when the value is not an IP address.</exception>
        public override IPAddress Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string? str = reader.GetString();
            if (str == null) throw new JsonException("An IP address value cannot be null.");
            return IPAddress.Parse(str);
        }

        public override void Write(Utf8JsonWriter writer, IPAddress value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString());
        }
    }
}
