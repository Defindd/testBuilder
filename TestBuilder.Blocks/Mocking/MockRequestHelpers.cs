using System.Text.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TestBuilder.Core.Checks;
using TestBuilder.Core.Templating;
using JsonException = Newtonsoft.Json.JsonException;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace TestBuilder.Blocks.Mocking;

/// <summary>РќРѕСЂРјР°Р»РёР·РѕРІР°РЅРЅС‹Р№ РІС…РѕРґСЏС‰РёР№ HTTP-Р·Р°РїСЂРѕСЃ РјРѕРєР°.</summary>
public sealed record MockIncomingRequest(
    string Method,
    string Path,
    string PathAndQuery,
    IReadOnlyDictionary<string, string> Query,
    IReadOnlyDictionary<string, string> Headers,
    string Body);

/// <summary>РџРѕСЃС‚СЂРѕРµРЅРёРµ РїРµСЂРµРјРµРЅРЅРѕР№ РІС…РѕРґСЏС‰РµРіРѕ Р·Р°РїСЂРѕСЃР°.</summary>
public static class MockRequestBuilder
{
    /// <summary>
    /// РЎС‚СЂРѕРёС‚ JSON-РѕР±СЉРµРєС‚ method/path/query/headers/body.
    /// </summary>
    public static JObject BuildRequestVariable(MockIncomingRequest request)
    {
        JToken? jsonBody = null;
        try
        {
            jsonBody = JToken.Parse(request.Body);
        }
        catch (JsonException)
        {
            // РўРµР»Рѕ РЅРµ JSON: СЃРѕС…СЂР°РЅСЏРµРј СЃС‚СЂРѕРєРѕР№.
        }

        var headers = new JObject();
        foreach (var pair in request.Headers)
        {
            headers[pair.Key] = pair.Value;
        }

        var query = new JObject();
        foreach (var pair in request.Query)
        {
            query[pair.Key] = pair.Value;
        }

        return new JObject
        {
            ["method"] = request.Method,
            ["path"] = request.Path,
            ["query"] = query,
            ["headers"] = headers,
            ["body"] = jsonBody ?? new JValue(request.Body),
        };
    }
}

/// <summary>РџСЂРѕРІРµСЂРєРё РІС…РѕРґСЏС‰РµРіРѕ Р·Р°РїСЂРѕСЃР° РїРѕ РѕРїРёСЃР°РЅРёСЋ РјРѕРєР°.</summary>
public static class MockRequestValidator
{
    /// <summary>РџСЂРѕРІРµСЂСЏРµС‚ Р·Р°РїСЂРѕСЃ Рё РІРѕР·РІСЂР°С‰Р°РµС‚ СЃРїРёСЃРѕРє РЅРµСЃРѕРѕС‚РІРµС‚СЃС‚РІРёР№.</summary>
    public static List<string> Validate(
        MockRegistration registration,
        MockIncomingRequest request,
        TemplateEngine templates,
        IReadOnlyDictionary<string, object>? variables)
    {
        var vars = CopyVariables(variables);
        var errors = new List<string>();

        if (!string.Equals(request.Path, registration.Path, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"РћР¶РёРґР°Р»СЃСЏ РїСѓС‚СЊ '{registration.Path}', РїРѕР»СѓС‡РµРЅ '{request.Path}'.");
        }

        if (registration.ExpectedMethod != Http.ReceiveRequestMethod.Any &&
            !string.Equals(
                request.Method,
                registration.ExpectedMethod.ToString(),
                StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"РћР¶РёРґР°Р»СЃСЏ РјРµС‚РѕРґ {registration.ExpectedMethod}, РїРѕР»СѓС‡РµРЅ {request.Method}.");
        }

        foreach (var item in registration.ExpectedHeaders ?? Enumerable.Empty<KeyValueItem>())
        {
            var name = templates.Resolve(item.Key, vars).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            var expected = templates.Resolve(item.Value, vars);
            if (!request.Headers.TryGetValue(name, out var actual))
            {
                errors.Add($"РћС‚СЃСѓС‚СЃС‚РІСѓРµС‚ Р·Р°РіРѕР»РѕРІРѕРє '{name}'.");
            }
            else if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                errors.Add($"Р—Р°РіРѕР»РѕРІРѕРє '{name}': РѕР¶РёРґР°Р»РѕСЃСЊ '{expected}', РїРѕР»СѓС‡РµРЅРѕ '{actual}'.");
            }
        }

        foreach (var item in registration.ExpectedQueryParams ?? Enumerable.Empty<KeyValueItem>())
        {
            var name = templates.Resolve(item.Key, vars).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            var expected = templates.Resolve(item.Value, vars);
            if (!request.Query.TryGetValue(name, out var actual))
            {
                errors.Add($"РћС‚СЃСѓС‚СЃС‚РІСѓРµС‚ query-РїР°СЂР°РјРµС‚СЂ '{name}'.");
            }
            else if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                errors.Add($"Query-РїР°СЂР°РјРµС‚СЂ '{name}': РѕР¶РёРґР°Р»РѕСЃСЊ '{expected}', РїРѕР»СѓС‡РµРЅРѕ '{actual}'.");
            }
        }

        var bodyContains = templates.Resolve(registration.ExpectedBodyContains, vars);
        if (bodyContains.Length > 0 &&
            !request.Body.Contains(bodyContains, StringComparison.Ordinal))
        {
            errors.Add($"РўРµР»Рѕ Р·Р°РїСЂРѕСЃР° РЅРµ СЃРѕРґРµСЂР¶РёС‚ '{bodyContains}'.");
        }

        JToken? jsonBody = null;
        var checks = registration.RequestChecks ?? new List<JsonPathCheck>();
        if (checks.Count > 0)
        {
            try
            {
                jsonBody = JToken.Parse(request.Body);
            }
            catch (JsonException)
            {
                errors.Add("РўРµР»Рѕ РІС…РѕРґСЏС‰РµРіРѕ Р·Р°РїСЂРѕСЃР° РЅРµ СЏРІР»СЏРµС‚СЃСЏ РєРѕСЂСЂРµРєС‚РЅС‹Рј JSON.");
            }
        }

        if (jsonBody is not null)
        {
            foreach (var check in checks)
            {
                if (check is null)
                {
                    errors.Add("Р’ СЃРїРёСЃРєРµ РїСЂРѕРІРµСЂРѕРє РЅР°Р№РґРµРЅ РїСѓСЃС‚РѕР№ СЌР»РµРјРµРЅС‚.");
                    continue;
                }

                var checkPath = templates.Resolve(check.Path, vars).Trim();
                if (checkPath.Length == 0)
                {
                    checkPath = "$";
                }

                var resolvedCheck = new JsonPathCheck
                {
                    Path = checkPath,
                    Operator = check.Operator,
                    ExpectedValue = templates.Resolve(check.ExpectedValue, vars),
                };

                JToken? token;
                try
                {
                    token = jsonBody.SelectToken(checkPath);
                }
                catch (JsonException ex)
                {
                    errors.Add($"РќРµРєРѕСЂСЂРµРєС‚РЅС‹Р№ JSONPath '{checkPath}': {ex.Message}");
                    continue;
                }

                var (success, message) = CheckEvaluator.Evaluate(token, resolvedCheck);
                if (!success)
                {
                    errors.Add(message);
                }
            }
        }

        return errors;
    }

    private static Dictionary<string, object> CopyVariables(
        IReadOnlyDictionary<string, object>? variables)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (variables is null)
        {
            return result;
        }

        foreach (var pair in variables)
        {
            result[pair.Key] = pair.Value;
        }

        return result;
    }
}

/// <summary>Р РµР·СѓР»СЊС‚Р°С‚ С€Р°Р±Р»РѕРЅРёР·Р°С†РёРё РѕС‚РІРµС‚Р° РјРѕРєР°.</summary>
public sealed record ResolvedMockResponse(
    int StatusCode,
    Dictionary<string, string> Headers,
    string Body,
    string VariableName);

/// <summary>РЁР°Р±Р»РѕРЅРёР·Р°С†РёСЏ РѕС‚РІРµС‚Р° СЃ СѓС‡С‘С‚РѕРј РІС…РѕРґСЏС‰РµРіРѕ Р·Р°РїСЂРѕСЃР°.</summary>
public static class MockResponseResolver
{
    /// <summary>
    /// Р РµР·РѕР»РІРёС‚ С‚РµР»Рѕ Рё Р·Р°РіРѕР»РѕРІРєРё РѕС‚РІРµС‚Р°. Р’ РїРµСЂРµРјРµРЅРЅС‹Рµ РґРѕР±Р°РІР»СЏРµС‚СЃСЏ РІС…РѕРґСЏС‰РёР№ Р·Р°РїСЂРѕСЃ
    /// РїРѕРґ РёРјРµРЅРµРј <see cref="MockRegistration.IncomingVariableName"/> (РёР»Рё <c>incoming</c>).
    /// </summary>
    public static ResolvedMockResponse Resolve(
        MockRegistration registration,
        MockIncomingRequest request,
        TemplateEngine templates,
        IReadOnlyDictionary<string, object>? baseVariables)
    {
        var variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (baseVariables is not null)
        {
            foreach (var pair in baseVariables)
            {
                variables[pair.Key] = pair.Value;
            }
        }

        var variableName = string.IsNullOrWhiteSpace(registration.IncomingVariableName)
            ? "incoming"
            : registration.IncomingVariableName.Trim();
        variables[variableName] = MockRequestBuilder.BuildRequestVariable(request);

        var body = templates.ResolveJson(registration.ResponseBody, variables);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in registration.ResponseHeaders ?? Enumerable.Empty<KeyValueItem>())
        {
            var name = templates.Resolve(item.Key, variables).Trim();
            if (name.Length == 0 ||
                string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Connection", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers[name] = templates.Resolve(item.Value, variables);
        }

        if (!headers.ContainsKey("Content-Type"))
        {
            headers["Content-Type"] = string.IsNullOrWhiteSpace(registration.ResponseContentType)
                ? "application/json"
                : registration.ResponseContentType.Trim();
        }

        return new ResolvedMockResponse(registration.ResponseStatusCode, headers, body, variableName);
    }
}

/// <summary>РЎРЅРёРјРѕРє РїРµСЂРµРјРµРЅРЅС‹С… РґР»СЏ РїРµСЂРµРґР°С‡Рё РІ MockServer.</summary>
public static class MockVariableSnapshot
{
    /// <summary>РџСЂРµРѕР±СЂР°Р·СѓРµС‚ РїРµСЂРµРјРµРЅРЅС‹Рµ РІ JSON-Р·РЅР°С‡РµРЅРёСЏ.</summary>
    public static Dictionary<string, JsonElement> Create(
        IReadOnlyDictionary<string, object>? variables)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (variables is null)
        {
            return result;
        }

        foreach (var pair in variables)
        {
            result[pair.Key] = ToJsonElement(pair.Value);
        }

        return result;
    }

    private static JsonElement ToJsonElement(object? value)
    {
        if (value is null)
        {
            return JsonSerializer.SerializeToElement<object?>(null);
        }

        try
        {
            if (value is JToken token)
            {
                var json = token.Type == JTokenType.String
                    ? JsonConvert.SerializeObject(token.Value<string>())
                    : token.ToString(Newtonsoft.Json.Formatting.None);
                using var document = JsonDocument.Parse(json);
                return document.RootElement.Clone();
            }

            return JsonSerializer.SerializeToElement(value);
        }
        catch (Exception)
        {
            return JsonSerializer.SerializeToElement(value.ToString());
        }
    }
}

