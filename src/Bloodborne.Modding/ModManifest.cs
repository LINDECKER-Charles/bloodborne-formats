using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bloodborne.Modding;

/// <summary>A package's <c>bbmod.json</c> (standard § 3).</summary>
public sealed partial record ModManifest(
    int Standard,
    string Id,
    string Name,
    string Version,
    int Order,
    Reservations Reserves,
    IReadOnlyList<Patch> Patches)
{
    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Reads and validates a manifest; every problem found is reported at once.</summary>
    public static ModManifest Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, ReadOptions);
        }
        catch (JsonException error)
        {
            throw new BbmodException($"{BbmodStandard.ManifestFileName} illisible : {error.Message}", error);
        }

        using (document)
        {
            var reader = new ManifestReader();
            var manifest = reader.Read(document.RootElement);
            return reader.Problems.Count == 0 ? manifest! : throw new BbmodException(reader.Problems);
        }
    }

    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("standard", Standard);
            writer.WriteString("id", Id);
            writer.WriteString("name", Name);
            writer.WriteString("version", Version);
            writer.WriteNumber("order", Order);
            writer.WriteStartObject("reserves");
            WriteRanges(writer, "eventFlags", Reserves.EventFlags);
            WriteRanges(writer, "events", Reserves.Events);
            WriteRanges(writer, "texts", Reserves.Texts);
            writer.WriteEndObject();
            writer.WriteStartArray("patches");
            foreach (var patch in Patches)
            {
                WritePatch(writer, patch);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,39}$")]
    private static partial Regex IdPattern();

    private static void WriteRanges(Utf8JsonWriter writer, string name, IReadOnlyList<IdRange> ranges)
    {
        writer.WriteStartArray(name);
        foreach (var range in ranges)
        {
            writer.WriteStringValue(range.ToString());
        }

        writer.WriteEndArray();
    }

    private static void WritePatch(Utf8JsonWriter writer, Patch patch)
    {
        writer.WriteStartObject();
        switch (patch)
        {
            case ParamPatch param:
                writer.WriteString("kind", "param");
                writer.WriteString("param", param.Param);
                writer.WriteStartObject("rows");
                foreach (var row in param.Changes.GroupBy(c => c.Row))
                {
                    writer.WriteStartObject(row.Key.ToString(CultureInfo.InvariantCulture));
                    foreach (var change in row)
                    {
                        writer.WriteStartObject(change.Field);
                        writer.WriteNumber(change.Operation.ToString().ToLowerInvariant(), change.Value);
                        writer.WriteEndObject();
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
                break;
            case EmevdPatch emevd:
                writer.WriteString("kind", "emevd");
                writer.WriteString("file", emevd.GamePath);
                writer.WriteString("fragment", emevd.Fragment);
                break;
            case EsdPatch esd:
                writer.WriteString("kind", "esd");
                writer.WriteStartArray("carriers");
                foreach (var carrier in esd.Carriers)
                {
                    writer.WriteStringValue(carrier);
                }

                writer.WriteEndArray();
                writer.WriteString("fragment", esd.Fragment);
                break;
            case FmgPatch fmg:
                writer.WriteString("kind", "fmg");
                writer.WriteString("bundle", fmg.Bundle.ToString().ToLowerInvariant());
                writer.WriteNumber("fmg", fmg.Fmg);
                writer.WriteStartObject("texts");
                foreach (var (id, languages) in fmg.Texts.OrderBy(t => t.Key))
                {
                    writer.WriteStartObject(id.ToString(CultureInfo.InvariantCulture));
                    foreach (var (language, text) in languages.OrderBy(l => l.Key, StringComparer.Ordinal))
                    {
                        writer.WriteString(language, text);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
                break;
            case FilePatch file:
                writer.WriteString("kind", "file");
                writer.WriteString("path", file.GamePath);
                writer.WriteString("source", file.Source);
                break;
            default:
                throw new ArgumentException($"Unknown patch {patch.GetType().Name}.", nameof(patch));
        }

        writer.WriteEndObject();
    }

    /// <summary>Collects every problem instead of stopping at the first, so one run shows the author all of them.</summary>
    private sealed class ManifestReader
    {
        public List<string> Problems { get; } = [];

        public ModManifest? Read(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                Problems.Add($"{BbmodStandard.ManifestFileName} : un objet JSON est attendu.");
                return null;
            }

            var standard = Integer(root, "standard", required: true) ?? 0;
            if (standard > BbmodStandard.Version)
            {
                Problems.Add($"Le paquet exige la version {standard} du standard bbmod ; cet outil connaît la version " +
                             $"{BbmodStandard.Version} : mettez-le à jour.");
            }
            else if (standard < 1)
            {
                Problems.Add("« standard » doit valoir 1 ou plus.");
            }

            var id = Text(root, "id") ?? "";
            if (id.Length > 0 && !IdPattern().IsMatch(id))
            {
                Problems.Add($"« id » invalide : « {id} » (minuscules, chiffres et tirets, 2 à 40 caractères).");
            }

            var manifest = new ModManifest(
                (int)standard,
                id,
                Text(root, "name") ?? "",
                Text(root, "version") ?? "",
                (int)(Integer(root, "order", required: false) ?? 0),
                ReadReservations(root),
                ReadPatches(root));
            return manifest;
        }

        private Reservations ReadReservations(JsonElement root)
        {
            if (!root.TryGetProperty("reserves", out var reserves))
            {
                return Reservations.None;
            }

            if (reserves.ValueKind != JsonValueKind.Object)
            {
                Problems.Add("« reserves » doit être un objet.");
                return Reservations.None;
            }

            foreach (var property in reserves.EnumerateObject().Where(p => p.Name is not ("eventFlags" or "events" or "texts")))
            {
                Problems.Add($"« reserves.{property.Name} » : type d'identifiant inconnu (eventFlags, events, texts).");
            }

            return new Reservations(Ranges(reserves, "eventFlags"), Ranges(reserves, "events"), Ranges(reserves, "texts"));
        }

        private List<IdRange> Ranges(JsonElement reserves, string name)
        {
            var ranges = new List<IdRange>();
            if (!reserves.TryGetProperty(name, out var list))
            {
                return ranges;
            }

            if (list.ValueKind != JsonValueKind.Array)
            {
                Problems.Add($"« reserves.{name} » doit être une liste.");
                return ranges;
            }

            foreach (var item in list.EnumerateArray())
            {
                var text = item.ValueKind switch
                {
                    JsonValueKind.String => item.GetString()!,
                    JsonValueKind.Number => item.GetRawText(),
                    _ => null,
                };
                try
                {
                    ranges.Add(text is null ? throw new BbmodException($"« reserves.{name} » : texte ou nombre attendu.") : IdRange.Parse(text));
                }
                catch (BbmodException error)
                {
                    Problems.Add(error.Message);
                }
            }

            return ranges;
        }

        private List<Patch> ReadPatches(JsonElement root)
        {
            var patches = new List<Patch>();
            if (!root.TryGetProperty("patches", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                Problems.Add("« patches » : une liste est attendue.");
                return patches;
            }

            var index = 0;
            foreach (var item in list.EnumerateArray())
            {
                var where = $"patches[{index++}]";
                if (item.ValueKind != JsonValueKind.Object)
                {
                    Problems.Add($"{where} : un objet est attendu.");
                    continue;
                }

                var patch = Text(item, "kind", where) switch
                {
                    "param" => ReadParam(item, where),
                    "emevd" => new EmevdPatch(GamePath(item, "file", where), PackagePath(item, "fragment", where)),
                    "esd" => new EsdPatch(Strings(item, "carriers", where), PackagePath(item, "fragment", where)),
                    "fmg" => ReadFmg(item, where),
                    "file" => new FilePatch(GamePath(item, "path", where), PackagePath(item, "source", where)),
                    null => null,
                    var other => Problem<Patch>($"{where} : « kind » inconnu : « {other} » (param, emevd, esd, fmg, file)."),
                };
                if (patch is not null)
                {
                    patches.Add(patch);
                }
            }

            return patches;
        }

        private ParamPatch? ReadParam(JsonElement item, string where)
        {
            var param = Text(item, "param", where);
            if (!item.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Object)
            {
                return Problem<ParamPatch>($"{where} : « rows » doit être un objet {{ \"<ligne>\": {{ \"<champ>\": {{ \"set\": <valeur> }} }} }}.");
            }

            var changes = new List<ParamFieldChange>();
            foreach (var row in rows.EnumerateObject())
            {
                if (!int.TryParse(row.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId))
                {
                    Problems.Add($"{where}.rows : « {row.Name} » n'est pas un identifiant de ligne.");
                    continue;
                }

                foreach (var field in row.Value.EnumerateObject())
                {
                    var at = $"{where}.rows.{row.Name}.{field.Name}";
                    var operations = field.Value.ValueKind == JsonValueKind.Object ? field.Value.EnumerateObject().ToList() : [];
                    if (operations is not [var operation])
                    {
                        Problems.Add($"{at} : un seul objet {{ \"set\" | \"max\" | \"min\": valeur }} est attendu.");
                        continue;
                    }

                    ParamOperation? kind = operation.Name switch
                    {
                        "set" => ParamOperation.Set,
                        "max" => ParamOperation.Max,
                        "min" => ParamOperation.Min,
                        _ => null,
                    };
                    if (kind is null || !operation.Value.TryGetInt64(out var value))
                    {
                        Problems.Add($"{at} : opération set, max ou min attendue, avec une valeur entière (la version 1 ne " +
                                     "modifie que les champs entiers).");
                        continue;
                    }

                    changes.Add(new ParamFieldChange(rowId, field.Name, kind.Value, value));
                }
            }

            return param is null ? null : new ParamPatch(param, changes);
        }

        private FmgPatch? ReadFmg(JsonElement item, string where)
        {
            TextBundle? bundle = Text(item, "bundle", where) switch
            {
                "menu" => TextBundle.Menu,
                "item" => TextBundle.Item,
                null => null,
                var other => Problem<TextBundle?>($"{where} : « bundle » inconnu : « {other} » (menu, item)."),
            };
            var fmg = Integer(item, "fmg", required: true, where);
            if (!item.TryGetProperty("texts", out var texts) || texts.ValueKind != JsonValueKind.Object)
            {
                return Problem<FmgPatch>($"{where} : « texts » doit être un objet {{ \"<id>\": {{ \"engus\": \"…\" }} }}.");
            }

            var entries = new Dictionary<int, IReadOnlyDictionary<string, string>>();
            foreach (var text in texts.EnumerateObject())
            {
                if (!int.TryParse(text.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var textId) ||
                    text.Value.ValueKind != JsonValueKind.Object)
                {
                    Problems.Add($"{where}.texts.{text.Name} : identifiant entier et objet de langues attendus.");
                    continue;
                }

                var languages = text.Value.EnumerateObject()
                    .Where(l => l.Value.ValueKind == JsonValueKind.String)
                    .ToDictionary(l => l.Name, l => l.Value.GetString()!, StringComparer.Ordinal);
                if (!languages.ContainsKey(FmgPatch.FallbackLanguage))
                {
                    Problems.Add($"{where}.texts.{text.Name} : le texte « {FmgPatch.FallbackLanguage} » est obligatoire.");
                }

                entries[textId] = languages;
            }

            return bundle is null || fmg is null ? null : new FmgPatch(bundle.Value, (int)fmg.Value, entries);
        }

        private T? Problem<T>(string message)
        {
            Problems.Add(message);
            return default;
        }

        private string? Text(JsonElement element, string name, string where = "")
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text)
            {
                return text;
            }

            Problems.Add($"{Prefix(where)}« {name} » : texte non vide attendu.");
            return null;
        }

        private long? Integer(JsonElement element, string name, bool required, string where = "")
        {
            if (element.TryGetProperty(name, out var value))
            {
                if (value.TryGetInt64(out var number))
                {
                    return number;
                }

                Problems.Add($"{Prefix(where)}« {name} » : entier attendu.");
                return null;
            }

            if (required)
            {
                Problems.Add($"{Prefix(where)}« {name} » manquant.");
            }

            return null;
        }

        private List<string> Strings(JsonElement element, string name, string where)
        {
            if (element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array &&
                list.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String) && list.GetArrayLength() > 0)
            {
                return [.. list.EnumerateArray().Select(v => v.GetString()!)];
            }

            Problems.Add($"{Prefix(where)}« {name} » : liste de textes non vide attendue.");
            return [];
        }

        /// <summary>A path under <c>dvdroot_ps4</c>, with forward slashes.</summary>
        private string GamePath(JsonElement element, string name, string where)
        {
            var text = Text(element, name, where);
            if (text is null)
            {
                return "";
            }

            var path = text.Replace('\\', '/');
            if (path.StartsWith(GameFolderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                Problems.Add($"{Prefix(where)}« {name} » : chemin sous dvdroot_ps4, sans ce préfixe : « {path[GameFolderPrefix.Length..]} ».");
            }

            return CheckRelative(path, name, where);
        }

        private string PackagePath(JsonElement element, string name, string where)
        {
            var text = Text(element, name, where);
            return text is null ? "" : CheckRelative(text.Replace('\\', '/'), name, where);
        }

        private string CheckRelative(string path, string name, string where)
        {
            if (path.StartsWith('/') || Path.IsPathRooted(path) || path.Split('/').Any(part => part is "" or "." or ".."))
            {
                Problems.Add($"{Prefix(where)}« {name} » : chemin relatif sans « .. » attendu : « {path} ».");
            }

            return path;
        }

        private static string Prefix(string where) => where.Length == 0 ? "" : where + " : ";

        private const string GameFolderPrefix = "dvdroot_ps4/";
    }
}
