using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class ToolParameterSchemaValidator
    {
        private static readonly HashSet<string> SupportedTypes =
            new HashSet<string>(
                new[]
                {
                    "object",
                    "array",
                    "string",
                    "number",
                    "integer",
                    "boolean",
                    "null"
                },
                StringComparer.Ordinal);

        private static readonly HashSet<string> UnsupportedKeywords =
            new HashSet<string>(
                new[]
                {
                    "$ref",
                    "allOf",
                    "anyOf",
                    "oneOf",
                    "not",
                    "if",
                    "then",
                    "else",
                    "const",
                    "pattern",
                    "format",
                    "multipleOf",
                    "exclusiveMinimum",
                    "exclusiveMaximum",
                    "patternProperties",
                    "dependencies",
                    "dependentRequired"
                },
                StringComparer.Ordinal);

        public static List<string> Validate(JObject schema)
        {
            var errors = new List<string>();
            ValidateSchema(
                schema,
                "$",
                requireObjectType: true,
                errors);
            return errors;
        }

        private static void ValidateSchema(
            JObject schema,
            string path,
            bool requireObjectType,
            List<string> errors)
        {
            foreach (JProperty property in schema.Properties())
            {
                if (UnsupportedKeywords.Contains(property.Name))
                {
                    errors.Add(
                        path + "." + property.Name +
                        " is not supported by LMReplacer tool validation.");
                }
            }

            HashSet<string> types = ReadSchemaTypes(
                schema["type"],
                path + ".type",
                errors);
            if (requireObjectType &&
                (types == null || !types.Contains("object")))
            {
                errors.Add(
                    path + ".type must include \"object\".");
            }

            JObject properties = null;
            if (schema["properties"] != null)
            {
                properties = schema["properties"] as JObject;
                if (properties == null)
                {
                    errors.Add(
                        path + ".properties must be an object.");
                }
            }

            var propertyNames = new HashSet<string>(
                properties == null
                    ? Enumerable.Empty<string>()
                    : properties.Properties().Select(item => item.Name),
                StringComparer.Ordinal);
            if (properties != null)
            {
                foreach (JProperty property in properties.Properties())
                {
                    var propertySchema = property.Value as JObject;
                    if (propertySchema == null)
                    {
                        errors.Add(
                            path + ".properties." + property.Name +
                            " must be an object schema.");
                        continue;
                    }

                    ValidateSchema(
                        propertySchema,
                        path + ".properties." + property.Name,
                        requireObjectType: false,
                        errors);
                }
            }

            ValidateRequired(
                schema["required"],
                propertyNames,
                path,
                errors);
            ValidateItems(schema, types, path, errors);
            ValidateAdditionalProperties(schema, path, errors);

            ValidateNonNegativeIntegerKeyword(
                schema,
                "minLength",
                path,
                errors);
            ValidateNonNegativeIntegerKeyword(
                schema,
                "maxLength",
                path,
                errors);
            ValidateNonNegativeIntegerKeyword(
                schema,
                "minItems",
                path,
                errors);
            ValidateNonNegativeIntegerKeyword(
                schema,
                "maxItems",
                path,
                errors);
            ValidateNumberKeyword(schema, "minimum", path, errors);
            ValidateNumberKeyword(schema, "maximum", path, errors);
            ValidateRange(schema, "minLength", "maxLength", path, errors);
            ValidateRange(schema, "minItems", "maxItems", path, errors);
            ValidateRange(schema, "minimum", "maximum", path, errors);
            ValidateEnum(schema, types, path, errors);
        }

        private static void ValidateRequired(
            JToken requiredToken,
            HashSet<string> propertyNames,
            string path,
            List<string> errors)
        {
            if (requiredToken == null)
            {
                return;
            }

            var required = requiredToken as JArray;
            if (required == null)
            {
                errors.Add(
                    path + ".required must be an array of strings.");
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JToken token in required)
            {
                if (token.Type != JTokenType.String ||
                    string.IsNullOrWhiteSpace((string)token))
                {
                    errors.Add(
                        path +
                        ".required must contain non-empty strings.");
                    continue;
                }

                string requiredName = (string)token;
                if (!seen.Add(requiredName))
                {
                    errors.Add(
                        path + ".required contains duplicate \"" +
                        requiredName + "\".");
                }

                if (!propertyNames.Contains(requiredName))
                {
                    errors.Add(
                        path + ".required references missing property \"" +
                        requiredName + "\".");
                }
            }
        }

        private static void ValidateItems(
            JObject schema,
            HashSet<string> types,
            string path,
            List<string> errors)
        {
            if (schema["items"] == null)
            {
                if (types != null && types.Contains("array"))
                {
                    errors.Add(
                        path + ".items is required for an array schema.");
                }

                return;
            }

            var items = schema["items"] as JObject;
            if (items == null)
            {
                errors.Add(
                    path + ".items must be an object schema.");
                return;
            }

            ValidateSchema(
                items,
                path + ".items",
                requireObjectType: false,
                errors);
        }

        private static void ValidateAdditionalProperties(
            JObject schema,
            string path,
            List<string> errors)
        {
            JToken token = schema["additionalProperties"];
            if (token == null || token.Type == JTokenType.Boolean)
            {
                return;
            }

            var additionalSchema = token as JObject;
            if (additionalSchema == null)
            {
                errors.Add(
                    path +
                    ".additionalProperties must be a boolean or object schema.");
                return;
            }

            ValidateSchema(
                additionalSchema,
                path + ".additionalProperties",
                requireObjectType: false,
                errors);
        }

        private static void ValidateEnum(
            JObject schema,
            HashSet<string> types,
            string path,
            List<string> errors)
        {
            var enumValues = schema["enum"] as JArray;
            if (schema["enum"] != null &&
                (enumValues == null || enumValues.Count == 0))
            {
                errors.Add(
                    path + ".enum must be a non-empty array.");
                return;
            }

            if (enumValues == null || types == null)
            {
                return;
            }

            foreach (JToken enumValue in enumValues)
            {
                if (!ToolSchemaTypeMatcher.MatchesAnyType(
                    enumValue,
                    types))
                {
                    errors.Add(
                        path +
                        ".enum contains a value outside the declared type.");
                    break;
                }
            }
        }

        private static HashSet<string> ReadSchemaTypes(
            JToken typeToken,
            string path,
            List<string> errors)
        {
            if (typeToken == null)
            {
                return null;
            }

            var types = new HashSet<string>(StringComparer.Ordinal);
            if (typeToken.Type == JTokenType.String)
            {
                AddSchemaType((string)typeToken, path, types, errors);
                return types;
            }

            var typeArray = typeToken as JArray;
            if (typeArray == null || typeArray.Count == 0)
            {
                errors.Add(
                    path +
                    " must be a type string or non-empty array of type strings.");
                return types;
            }

            foreach (JToken token in typeArray)
            {
                if (token.Type != JTokenType.String)
                {
                    errors.Add(
                        path + " must contain only type strings.");
                    continue;
                }

                AddSchemaType(
                    (string)token,
                    path,
                    types,
                    errors);
            }

            return types;
        }

        private static void AddSchemaType(
            string type,
            string path,
            HashSet<string> types,
            List<string> errors)
        {
            if (!SupportedTypes.Contains(type ?? string.Empty))
            {
                errors.Add(
                    path + " contains unsupported type \"" +
                    (type ?? string.Empty) + "\".");
                return;
            }

            if (!types.Add(type))
            {
                errors.Add(
                    path + " contains duplicate type \"" + type + "\".");
            }
        }

        private static void ValidateNonNegativeIntegerKeyword(
            JObject schema,
            string keyword,
            string path,
            List<string> errors)
        {
            JToken token = schema[keyword];
            if (token == null)
            {
                return;
            }

            int? value = ToolSchemaNumberReader.ReadInteger(token);
            if (!value.HasValue || value.Value < 0)
            {
                errors.Add(
                    path + "." + keyword +
                    " must be a non-negative integer.");
            }
        }

        private static void ValidateNumberKeyword(
            JObject schema,
            string keyword,
            string path,
            List<string> errors)
        {
            JToken token = schema[keyword];
            if (token != null &&
                !ToolSchemaNumberReader.ReadNumber(token).HasValue)
            {
                errors.Add(
                    path + "." + keyword +
                    " must be a finite number.");
            }
        }

        private static void ValidateRange(
            JObject schema,
            string minimumKeyword,
            string maximumKeyword,
            string path,
            List<string> errors)
        {
            double? minimum =
                ToolSchemaNumberReader.ReadNumber(
                    schema[minimumKeyword]);
            double? maximum =
                ToolSchemaNumberReader.ReadNumber(
                    schema[maximumKeyword]);
            if (minimum.HasValue &&
                maximum.HasValue &&
                minimum.Value > maximum.Value)
            {
                errors.Add(
                    path + "." + minimumKeyword +
                    " must not exceed " + maximumKeyword + ".");
            }
        }
    }
}
