using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class ToolArgumentValidator
    {
        public static List<string> Validate(
            JObject arguments,
            JObject schema)
        {
            var errors = new List<string>();
            ValidateValue(arguments, schema, "$", errors);
            return errors;
        }

        private static void ValidateValue(
            JToken value,
            JObject schema,
            string path,
            List<string> errors)
        {
            HashSet<string> types = ReadSchemaTypes(schema["type"]);
            if (types != null &&
                types.Count > 0 &&
                !ToolSchemaTypeMatcher.MatchesAnyType(value, types))
            {
                errors.Add(
                    path + " must be " +
                    string.Join(" or ", types) +
                    ", but was " +
                    ToolSchemaTypeMatcher.Describe(value) + ".");
                return;
            }

            var enumValues = schema["enum"] as JArray;
            if (enumValues != null &&
                !enumValues.Any(item => JToken.DeepEquals(item, value)))
            {
                errors.Add(
                    path + " is not one of the allowed enum values.");
                return;
            }

            switch (value.Type)
            {
                case JTokenType.Object:
                    ValidateObjectValue(
                        (JObject)value,
                        schema,
                        path,
                        errors);
                    break;
                case JTokenType.Array:
                    ValidateArrayValue(
                        (JArray)value,
                        schema,
                        path,
                        errors);
                    break;
                case JTokenType.String:
                    ValidateStringValue(
                        (string)value,
                        schema,
                        path,
                        errors);
                    break;
                case JTokenType.Integer:
                case JTokenType.Float:
                    ValidateNumberValue(
                        value.Value<double>(),
                        schema,
                        path,
                        errors);
                    break;
            }
        }

        private static void ValidateObjectValue(
            JObject value,
            JObject schema,
            string path,
            List<string> errors)
        {
            var properties = schema["properties"] as JObject;
            var required = schema["required"] as JArray;
            if (required != null)
            {
                foreach (JToken requiredToken in required)
                {
                    string requiredName = (string)requiredToken;
                    if (value[requiredName] == null)
                    {
                        errors.Add(
                            path + " is missing required property \"" +
                            requiredName + "\".");
                    }
                }
            }

            foreach (JProperty property in value.Properties())
            {
                var propertySchema =
                    properties?[property.Name] as JObject;
                if (propertySchema != null)
                {
                    ValidateValue(
                        property.Value,
                        propertySchema,
                        path + "." + property.Name,
                        errors);
                    continue;
                }

                JToken additionalProperties =
                    schema["additionalProperties"];
                if (additionalProperties?.Type == JTokenType.Boolean &&
                    !additionalProperties.Value<bool>())
                {
                    errors.Add(
                        path + " contains unsupported property \"" +
                        property.Name + "\".");
                }
                else if (additionalProperties is JObject additionalSchema)
                {
                    ValidateValue(
                        property.Value,
                        additionalSchema,
                        path + "." + property.Name,
                        errors);
                }
            }
        }

        private static void ValidateArrayValue(
            JArray value,
            JObject schema,
            string path,
            List<string> errors)
        {
            int? minItems =
                ToolSchemaNumberReader.ReadInteger(schema["minItems"]);
            int? maxItems =
                ToolSchemaNumberReader.ReadInteger(schema["maxItems"]);
            if (minItems.HasValue && value.Count < minItems.Value)
            {
                errors.Add(
                    path + " must contain at least " +
                    minItems.Value + " items.");
            }

            if (maxItems.HasValue && value.Count > maxItems.Value)
            {
                errors.Add(
                    path + " must contain at most " +
                    maxItems.Value + " items.");
            }

            var itemSchema = schema["items"] as JObject;
            if (itemSchema == null)
            {
                return;
            }

            for (int index = 0; index < value.Count; index++)
            {
                ValidateValue(
                    value[index],
                    itemSchema,
                    path + "[" + index + "]",
                    errors);
            }
        }

        private static void ValidateStringValue(
            string value,
            JObject schema,
            string path,
            List<string> errors)
        {
            int? minLength =
                ToolSchemaNumberReader.ReadInteger(schema["minLength"]);
            int? maxLength =
                ToolSchemaNumberReader.ReadInteger(schema["maxLength"]);
            int length = (value ?? string.Empty).Length;
            if (minLength.HasValue && length < minLength.Value)
            {
                errors.Add(
                    path + " must contain at least " +
                    minLength.Value + " characters.");
            }

            if (maxLength.HasValue && length > maxLength.Value)
            {
                errors.Add(
                    path + " must contain at most " +
                    maxLength.Value + " characters.");
            }
        }

        private static void ValidateNumberValue(
            double value,
            JObject schema,
            string path,
            List<string> errors)
        {
            double? minimum =
                ToolSchemaNumberReader.ReadNumber(schema["minimum"]);
            double? maximum =
                ToolSchemaNumberReader.ReadNumber(schema["maximum"]);
            if (minimum.HasValue && value < minimum.Value)
            {
                errors.Add(
                    path + " must be at least " + minimum.Value + ".");
            }

            if (maximum.HasValue && value > maximum.Value)
            {
                errors.Add(
                    path + " must be at most " + maximum.Value + ".");
            }
        }

        private static HashSet<string> ReadSchemaTypes(JToken typeToken)
        {
            if (typeToken == null)
            {
                return null;
            }

            if (typeToken.Type == JTokenType.String)
            {
                return new HashSet<string>(
                    new[] { (string)typeToken },
                    System.StringComparer.Ordinal);
            }

            var typeArray = typeToken as JArray;
            return typeArray == null
                ? null
                : new HashSet<string>(
                    typeArray.Values<string>(),
                    System.StringComparer.Ordinal);
        }
    }

    internal static class ToolSchemaTypeMatcher
    {
        public static bool MatchesAnyType(
            JToken value,
            IEnumerable<string> types)
        {
            return types.Any(type => MatchesType(value, type));
        }

        public static string Describe(JToken value)
        {
            switch (value.Type)
            {
                case JTokenType.Object:
                    return "object";
                case JTokenType.Array:
                    return "array";
                case JTokenType.String:
                    return "string";
                case JTokenType.Integer:
                    return "integer";
                case JTokenType.Float:
                    return "number";
                case JTokenType.Boolean:
                    return "boolean";
                case JTokenType.Null:
                    return "null";
                default:
                    return value.Type.ToString();
            }
        }

        private static bool MatchesType(
            JToken value,
            string type)
        {
            switch (type)
            {
                case "object":
                    return value.Type == JTokenType.Object;
                case "array":
                    return value.Type == JTokenType.Array;
                case "string":
                    return value.Type == JTokenType.String;
                case "number":
                    return value.Type == JTokenType.Integer ||
                           value.Type == JTokenType.Float;
                case "integer":
                    return value.Type == JTokenType.Integer;
                case "boolean":
                    return value.Type == JTokenType.Boolean;
                case "null":
                    return value.Type == JTokenType.Null;
                default:
                    return false;
            }
        }
    }

    internal static class ToolSchemaNumberReader
    {
        public static int? ReadInteger(JToken token)
        {
            if (token == null || token.Type != JTokenType.Integer)
            {
                return null;
            }

            try
            {
                return token.Value<int>();
            }
            catch
            {
                return null;
            }
        }

        public static double? ReadNumber(JToken token)
        {
            if (token == null ||
                (token.Type != JTokenType.Integer &&
                 token.Type != JTokenType.Float))
            {
                return null;
            }

            try
            {
                double value = token.Value<double>();
                return double.IsNaN(value) || double.IsInfinity(value)
                    ? (double?)null
                    : value;
            }
            catch
            {
                return null;
            }
        }
    }
}
