using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace UcrNext.Core;

/// <summary>
/// Describes every setting a profile can have, read from the model classes themselves, so a setting added to
/// them shows up here (and in the automation API) without further work. The explanations come from the
/// compiler's documentation file, UcrNext.Core.xml next to the app; without it only they are missing.
/// </summary>
public static class SettingsSchema
{
    private static readonly Type[] Types =
    {
        typeof(Profile), typeof(Binding), typeof(AxisSettings), typeof(CurvePoint), typeof(InputRef), typeof(OutputRef),
        typeof(StateCondition), typeof(BindingGroup), typeof(DeviceMatch), typeof(DeviceSlot),
        // Not the type of any setting, but what OutputRef.Index stands for.
        typeof(XboxButton), typeof(XboxAxis), typeof(Ds4Button), typeof(MouseButton), typeof(MouseAxis), typeof(VJoyAxis),
    };

    public static JsonObject Build()
    {
        var docs = LoadDocs();
        var result = new JsonObject();
        var queue = new Queue<Type>(Types);
        while (queue.Count > 0)
        {
            var t = queue.Dequeue();
            if (result.ContainsKey(t.Name)) continue;
            var entry = new JsonObject();
            if (docs.GetValueOrDefault("T:" + t.FullName) is { } about) entry["About"] = about;
            if (t.IsEnum)
            {
                var values = new JsonArray();
                foreach (var v in Enum.GetValues(t))
                {
                    var row = new JsonObject { ["Value"] = v.ToString(), ["Index"] = Convert.ToInt32(v) };
                    if (docs.GetValueOrDefault($"F:{t.FullName}.{v}") is { } d) row["About"] = d;
                    if (v is BindingMode mode)
                    {
                        row["ExtraInputs"] = new JsonArray(Binding.ExtraInputNames(mode).Select(n => (JsonNode?)n).ToArray());
                        row["NeedsInput"] = Binding.NeedsInput(mode);
                        row["NeedsOutput"] = Binding.NeedsOutput(mode);
                    }
                    values.Add(row);
                }
                entry["Values"] = values;
            }
            else
            {
                object defaults = Activator.CreateInstance(t)!;
                var settings = new JsonObject();
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!p.CanWrite || p.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
                    var row = new JsonObject { ["Type"] = TypeName(p.PropertyType) };
                    if (p.PropertyType != typeof(Guid)) row["Default"] = JsonSerializer.SerializeToNode(p.GetValue(defaults), p.PropertyType);
                    if (docs.GetValueOrDefault($"P:{t.FullName}.{p.Name}") is { } d) row["About"] = d;
                    settings[p.Name] = row;
                    if ((Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) is { IsEnum: true } e) queue.Enqueue(e);
                }
                entry["Settings"] = settings;
            }
            result[t.Name] = entry;
        }
        return result;
    }

    private static string TypeName(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return TypeName(inner) + " or null";
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) return "list of " + TypeName(t.GetGenericArguments()[0]);
        if (t == typeof(string)) return "text";
        if (t == typeof(bool)) return "true/false";
        if (t == typeof(int)) return "whole number";
        if (t == typeof(double)) return "number";
        if (t == typeof(Guid)) return "id";
        if (t == typeof(DateTimeOffset)) return "date and time";
        return t.Name;
    }

    private static Dictionary<string, string> LoadDocs()
    {
        var docs = new Dictionary<string, string>();
        try
        {
            foreach (var m in XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UcrNext.Core.xml")).Descendants("member"))
            {
                if (m.Attribute("name")?.Value is not { } name || m.Element("summary") is not { } summary) continue;
                foreach (var see in summary.Descendants().Where(e => e.Attribute("cref") is not null).ToList())
                    see.ReplaceWith(see.Attribute("cref")!.Value.Split('.', ':')[^1]);
                docs[name] = Regex.Replace(summary.Value, @"\s+", " ").Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { /* no explanations */ }
        return docs;
    }
}
