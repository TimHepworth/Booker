using System.Text.Json;
using System.Text.Json.Nodes;
using Booker.Application.Templates;

namespace Booker.Application.Configuration;

/// <summary>
/// Applies business overrides (path → JSON value) to a template's settings. Paths have the forms the template
/// schema allows (TEMPLATE_SCHEMA §7): diary.x, bookingRules.x, capabilities.Code.parameter and
/// capabilities.Code.enabled. Generic: no path is special-cased by name.
/// </summary>
public static class OverrideApplier
{
    /// <summary>Applies overrides to the original template JSON (used to validate a proposed override).</summary>
    public static JsonObject ApplyToSource(JsonObject source, IEnumerable<KeyValuePair<string, string>> overrides)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(overrides);
        foreach (var (path, valueJson) in overrides)
        {
            var parts = path.Split('.');
            if (parts.Length < 2 || parts[0] == "terminology")
            {
                continue;
            }

            JsonNode target = source;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                var next = target[parts[i]];
                if (next is null)
                {
                    next = new JsonObject();
                    target[parts[i]] = next;
                }

                target = next;
            }

            target[parts[^1]] = JsonNode.Parse(valueJson);
        }

        return source;
    }

    /// <summary>Applies the diary.* and bookingRules.* overrides to typed settings.</summary>
    public static T ApplySection<T>(T settings, string section, IReadOnlyDictionary<string, string> overrides)
    {
        var prefix = section + ".";
        var relevant = overrides.Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (relevant.Count == 0)
        {
            return settings;
        }

        var node = JsonSerializer.SerializeToNode(settings, TemplateValidator.SerializerOptions)!.AsObject();
        foreach (var (path, valueJson) in relevant)
        {
            var property = path[prefix.Length..];
            if (node.ContainsKey(property))
            {
                node[property] = JsonNode.Parse(valueJson);
            }
        }

        return node.Deserialize<T>(TemplateValidator.SerializerOptions)
            ?? throw new InvalidOperationException($"Overrides produced an empty {typeof(T).Name}.");
    }

    /// <summary>A capability's declared entry with its capabilities.Code.* overrides applied.</summary>
    public static (bool Enabled, JsonObject Parameters) ApplyCapability(TemplateCapability capability, IReadOnlyDictionary<string, string> overrides)
    {
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(overrides);
        var prefix = $"capabilities.{capability.Code}.";
        var enabled = capability.IsEnabled;
        var parameters = capability.Parameters.DeepClone().AsObject();
        foreach (var (path, valueJson) in overrides.Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var name = path[prefix.Length..];
            var value = JsonNode.Parse(valueJson);
            if (name == "enabled")
            {
                enabled = value?.GetValue<bool>() ?? enabled;
            }
            else
            {
                parameters[name] = value;
            }
        }

        return (enabled, parameters);
    }
}
