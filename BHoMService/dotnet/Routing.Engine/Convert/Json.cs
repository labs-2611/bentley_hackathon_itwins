using System;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using BH.oM.Base.Attributes;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Convert
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Reads a RoutingRequest from contract JSON. Unknown properties, a schemaVersion other than 1.0 and units other than metres are rejected.")]
        [Input("json", "RoutingRequest JSON, as contract/routing-request.schema.json describes.")]
        [Output("request", "The request, or null when the JSON is not a valid request. The reason is recorded as an error.")]
        public static RoutingRequest ToRoutingRequest(string json)
        {
            RoutingRequest request = FromJson<RoutingRequest>(json);
            if (request == null || !CheckHeader(request.SchemaVersion, request.Units))
                return null;

            return request;
        }

        /***************************************************/

        [Description("Reads a RoutingResponse from contract JSON. Unknown properties, a schemaVersion other than 1.0 and units other than metres are rejected.")]
        [Input("json", "RoutingResponse JSON, as contract/routing-response.schema.json describes.")]
        [Output("response", "The response, or null when the JSON is not a valid response. The reason is recorded as an error.")]
        public static RoutingResponse ToRoutingResponse(string json)
        {
            RoutingResponse response = FromJson<RoutingResponse>(json);
            if (response == null || !CheckHeader(response.SchemaVersion, response.Units))
                return null;

            return response;
        }

        /***************************************************/

        [Description("Writes a RoutingRequest as contract JSON: camelCase names, enum values as their schema strings, optional fields left out when null.")]
        [Input("request", "The request to write.")]
        [Output("json", "RoutingRequest JSON on one line.")]
        public static string ToJson(this RoutingRequest request)
        {
            return JsonSerializer.Serialize(request, m_Options);
        }

        /***************************************************/

        [Description("Writes a RoutingResponse as contract JSON: camelCase names, enum values as their schema strings, optional fields left out when null.")]
        [Input("response", "The response to write.")]
        [Output("json", "RoutingResponse JSON on one line.")]
        public static string ToJson(this RoutingResponse response)
        {
            return JsonSerializer.Serialize(response, m_Options);
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static T FromJson<T>(string json)
            where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                BH.Engine.Base.Compute.RecordError($"Cannot read a {typeof(T).Name} from empty JSON.");
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(json, m_Options);
            }
            catch (JsonException e)
            {
                BH.Engine.Base.Compute.RecordError($"Cannot read a {typeof(T).Name}: {e.Message}");
                return null;
            }
        }

        /***************************************************/

        private static bool CheckHeader(string schemaVersion, string units)
        {
            if (schemaVersion != "1.0")
            {
                BH.Engine.Base.Compute.RecordError($"Unsupported schemaVersion '{schemaVersion}'. Expected '1.0'.");
                return false;
            }

            if (units != "m")
            {
                BH.Engine.Base.Compute.RecordError($"Unsupported units '{units}'. The contract uses metres ('m').");
                return false;
            }

            return true;
        }

        /***************************************************/
        /**** Private Fields                            ****/
        /***************************************************/

        private static readonly JsonSerializerOptions m_Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
        };

        /***************************************************/
    }
}
