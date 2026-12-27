using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrTooling.Core.Validation.Schema;

/// <summary>One schema failure: the RFC 6901 pointer of the instance node and a message that never quotes instance values.</summary>
internal readonly record struct SchemaError(string Pointer, string Message);

/// <summary>
/// A closed-keyword JSON Schema 2020-12 evaluator for exactly the keywords the v1 schemas use (design
/// review 2026-12-11, M0-plan WI-04 "INV-SCHEMA engine"). Core is BCL-only, so there is no schema library.
/// <list type="bullet">
/// <item>Assertions: <c>type</c>, <c>required</c>, <c>properties</c>, <c>additionalProperties</c>,
/// <c>pattern</c>, <c>items</c>, <c>minLength</c>, <c>maxLength</c>, <c>enum</c>, <c>const</c>,
/// <c>minimum</c>, <c>maximum</c>, <c>uniqueItems</c>, <c>minItems</c>, <c>dependentRequired</c>.</item>
/// <item>Applicators: <c>$ref</c> (with sibling keywords, as 2020-12 allows), <c>allOf</c>,
/// <c>anyOf</c>, <c>oneOf</c>, <c>not</c>, <c>if</c>/<c>then</c>.</item>
/// <item>Structure and annotations: <c>$schema</c> (root only, must be 2020-12), <c>$id</c> (root
/// only), <c>$defs</c>, <c>title</c>, <c>description</c>, and <c>format</c> as an annotation only
/// (2020-12's default).</item>
/// </list>
/// Any other keyword, an <c>$id</c> below the root, or a <c>$ref</c> that is not
/// <c>[registered $id]#/json/pointer</c> fails the load with <see cref="SchemaLoadException"/>.
/// Lengths count code points. Patterns use ECMA semantics (<see cref="EcmaPattern"/>).
/// Numbers compare exactly (<see cref="JsonNumber"/>).
/// </summary>
internal sealed class SchemaSet
{
    public const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>The keywords this evaluator implements. Everything else is refused.</summary>
    public static IReadOnlySet<string> SupportedKeywords { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "$schema", "$id", "$defs", "$ref", "title", "description", "format",
        "type", "required", "properties", "additionalProperties", "pattern", "items",
        "minLength", "maxLength", "enum", "const", "minimum", "maximum", "uniqueItems", "minItems", "dependentRequired",
        "allOf", "anyOf", "oneOf", "not", "if", "then",
    };

    private static readonly string[] TypeNames = ["object", "array", "string", "number", "integer", "boolean", "null"];

    private readonly Dictionary<string, JsonElement> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Id, string Pointer), Node> _nodes = [];

    private SchemaSet()
    {
    }

    /// <summary>Loads and fully compiles every schema; each must have a root <c>$id</c>.</summary>
    /// <exception cref="SchemaLoadException">A schema is outside the supported subset.</exception>
    public static SchemaSet Load(IEnumerable<string> schemaJsonTexts)
    {
        ArgumentNullException.ThrowIfNull(schemaJsonTexts);
        var set = new SchemaSet();
        foreach (string text in schemaJsonTexts)
        {
            JsonElement root;
            try
            {
                using JsonDocument document = JsonDocument.Parse(text);
                root = document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new SchemaLoadException("A schema is not valid JSON.", ex);
            }

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("$id", out JsonElement id) || id.ValueKind != JsonValueKind.String)
            {
                throw new SchemaLoadException("A schema must be an object with a string $id.");
            }

            if (!set._documents.TryAdd(id.GetString()!, root))
            {
                throw new SchemaLoadException("Two schemas have the same $id.");
            }
        }

        // Compile every schema object reachable from each root, including every $defs entry, so an
        // unsupported keyword anywhere fails the load even if nothing references it yet.
        foreach (string id in set._documents.Keys.ToArray())
        {
            _ = set.Compile(id, string.Empty);
            set.CompileDefs(id, string.Empty, set._documents[id]);
        }

        // Resolving a $ref can compile a node not seen yet; repeat until every $ref is bound.
        Node[] pending;
        while ((pending = set._nodes.Values.Where(n => n.NeedsRef).ToArray()).Length > 0)
        {
            foreach (Node node in pending)
            {
                node.ResolveRef(set);
            }
        }

        return set;
    }

    /// <summary>The ids of the loaded schemas.</summary>
    public IReadOnlyCollection<string> Ids => _documents.Keys;

    /// <summary>Every keyword used anywhere in the loaded schemas (for the inventory test).</summary>
    public IReadOnlySet<string> KeywordsInUse => _nodes.Values.SelectMany(n => n.Keywords).ToHashSet(StringComparer.Ordinal);

    /// <summary>Evaluates <paramref name="instance"/> against the schema with <paramref name="schemaId"/>; empty when valid.</summary>
    public IReadOnlyList<SchemaError> Evaluate(string schemaId, JsonElement instance)
    {
        if (!_nodes.TryGetValue((schemaId, string.Empty), out Node? root))
        {
            throw new ArgumentException("No schema with that $id is loaded.", nameof(schemaId));
        }

        var errors = new List<SchemaError>();
        root.Evaluate(instance, string.Empty, errors);
        return errors;
    }

    /// <summary>
    /// README §9.2 stage 2 "Typed values": every instance value that a schema node of type
    /// <c>integer</c> or with <c>format: date-time</c> applies to must also be one the C# types hold
    /// exactly (<see cref="TypedValueRules"/>). Runs on any well-formed instance, whether or not
    /// <see cref="Evaluate"/> passes, and reports each failing value once at its own pointer.
    /// <para>
    /// The walk follows every subschema that can apply to a value (<c>$ref</c>, <c>properties</c>,
    /// <c>additionalProperties</c>, <c>items</c>, <c>allOf</c>, <c>anyOf</c>, <c>oneOf</c>,
    /// <c>then</c>), without asking whether a branch matches; <c>if</c> and <c>not</c> are tests and are
    /// not followed. In the v1 schemas a member name has one type wherever it appears, so following
    /// every branch reports no value a matching branch would not.
    /// </para>
    /// </summary>
    public IReadOnlyList<SchemaError> EvaluateTypedValues(string schemaId, JsonElement instance)
    {
        if (!_nodes.TryGetValue((schemaId, string.Empty), out Node? root))
        {
            throw new ArgumentException("No schema with that $id is loaded.", nameof(schemaId));
        }

        var errors = new List<SchemaError>();
        root.CollectTypedValues(instance, string.Empty, errors, []);
        return errors;
    }

    internal static string Escape(string name) => name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    // Code points: a valid surrogate pair counts once; a lone surrogate counts once (ajv's ucs2length).
    internal static int CodePointLength(string value)
    {
        int length = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }

            length++;
        }

        return length;
    }

    /// <summary>JSON equality as JSON Schema defines it: numbers by value, objects regardless of member order.</summary>
    internal static bool JsonEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
        {
            return false;
        }

        switch (a.ValueKind)
        {
            case JsonValueKind.Number:
                return JsonNumber.From(a).Equals(JsonNumber.From(b));
            case JsonValueKind.String:
                return string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal);
            case JsonValueKind.Array:
                if (a.GetArrayLength() != b.GetArrayLength())
                {
                    return false;
                }

                using (JsonElement.ArrayEnumerator ea = a.EnumerateArray(), eb = b.EnumerateArray())
                {
                    while (ea.MoveNext() && eb.MoveNext())
                    {
                        if (!JsonEquals(ea.Current, eb.Current))
                        {
                            return false;
                        }
                    }
                }

                return true;
            case JsonValueKind.Object:
                var left = a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var right = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                return left.Count == right.Count && left.All(kv => right.TryGetValue(kv.Key, out JsonElement v) && JsonEquals(kv.Value, v));
            default:
                return true; // true, false, null
        }
    }

    private void CompileDefs(string id, string pointer, JsonElement schema)
    {
        if (schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("$defs", out JsonElement defs))
        {
            foreach (JsonProperty def in defs.EnumerateObject())
            {
                string defPointer = $"{pointer}/$defs/{Escape(def.Name)}";
                _ = Compile(id, defPointer);
                CompileDefs(id, defPointer, def.Value);
            }
        }
    }

    private Node Compile(string id, string pointer)
    {
        if (_nodes.TryGetValue((id, pointer), out Node? existing))
        {
            return existing;
        }

        JsonElement element = Resolve(id, pointer);
        var node = new Node(id, pointer);
        _nodes[(id, pointer)] = node;
        node.Compile(this, element);
        return node;
    }

    private JsonElement Resolve(string id, string pointer)
    {
        if (!_documents.TryGetValue(id, out JsonElement current))
        {
            throw new SchemaLoadException($"$ref names an unknown schema id \"{id}\".");
        }

        if (pointer.Length == 0)
        {
            return current;
        }

        if (pointer[0] != '/')
        {
            throw new SchemaLoadException($"$ref fragment \"{pointer}\" is not a JSON pointer.");
        }

        foreach (string raw in pointer[1..].Split('/'))
        {
            string token = raw.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(token, out JsonElement next))
            {
                current = next;
            }
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < current.GetArrayLength())
            {
                current = current[index];
            }
            else
            {
                throw new SchemaLoadException($"$ref \"{id}#{pointer}\" does not resolve.");
            }
        }

        return current;
    }

    private sealed class Node(string id, string pointer)
    {
        private bool? _boolean;
        private string[]? _types;
        private string? _refText;
        private Node? _ref;
        private List<(string Name, Node Schema)>? _properties;
        private bool _hasAdditional;
        private Node? _additional;
        private string[]? _required;
        private EcmaPattern? _pattern;
        private Node? _items;
        private int? _minLength;
        private int? _maxLength;
        private int? _minItems;
        private JsonElement[]? _enum;
        private JsonElement? _const;
        private JsonNumber? _minimum;
        private JsonNumber? _maximum;
        private bool _uniqueItems;
        private Node? _if;
        private Node? _then;
        private Node[]? _allOf;
        private Node[]? _anyOf;
        private Node[]? _oneOf;
        private Node? _not;
        private List<(string Name, string[] Required)>? _dependentRequired;
        private string? _format;

        public string Id { get; } = id;

        public string Pointer { get; } = pointer;

        public List<string> Keywords { get; } = [];

        public void Compile(SchemaSet set, JsonElement schema)
        {
            if (schema.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                _boolean = schema.ValueKind == JsonValueKind.True;
                return;
            }

            if (schema.ValueKind != JsonValueKind.Object)
            {
                throw Fail("a schema must be an object or a boolean");
            }

            foreach (JsonProperty keyword in schema.EnumerateObject())
            {
                string name = keyword.Name;
                JsonElement value = keyword.Value;
                if (!SupportedKeywords.Contains(name))
                {
                    throw Fail($"keyword \"{name}\" is not supported by the closed-keyword evaluator");
                }

                Keywords.Add(name);
                string child = $"{Pointer}/{Escape(name)}";
                switch (name)
                {
                    case "$schema":
                        if (Pointer.Length != 0 || value.ValueKind != JsonValueKind.String || value.GetString() != Draft202012)
                        {
                            throw Fail($"$schema must be \"{Draft202012}\" and only at the root");
                        }

                        break;
                    case "$id":
                        if (Pointer.Length != 0)
                        {
                            throw Fail("$id is only supported at the root");
                        }

                        break;
                    case "$defs":
                        RequireKind(value, JsonValueKind.Object, name);
                        break;
                    case "title" or "description":
                        RequireKind(value, JsonValueKind.String, name);
                        break;
                    case "format":
                        RequireKind(value, JsonValueKind.String, name);
                        _format = value.GetString();
                        break;
                    case "$ref":
                        RequireKind(value, JsonValueKind.String, name);
                        _refText = value.GetString();
                        break;
                    case "type":
                        _types = value.ValueKind == JsonValueKind.Array
                            ? value.EnumerateArray().Select(t => TypeName(t)).ToArray()
                            : [TypeName(value)];
                        break;
                    case "required":
                        _required = StringArray(value, name);
                        break;
                    case "properties":
                        RequireKind(value, JsonValueKind.Object, name);
                        _properties = value.EnumerateObject()
                            .Select(p => (p.Name, set.Compile(Id, $"{child}/{Escape(p.Name)}")))
                            .ToList();
                        break;
                    case "additionalProperties":
                        _hasAdditional = true;
                        _additional = set.Compile(Id, child);
                        break;
                    case "pattern":
                        RequireKind(value, JsonValueKind.String, name);
                        _pattern = EcmaPattern.Translate(value.GetString()!);
                        break;
                    case "items":
                        _items = set.Compile(Id, child);
                        break;
                    case "minLength":
                        _minLength = NonNegative(value, name);
                        break;
                    case "maxLength":
                        _maxLength = NonNegative(value, name);
                        break;
                    case "minItems":
                        _minItems = NonNegative(value, name);
                        break;
                    case "enum":
                        RequireKind(value, JsonValueKind.Array, name);
                        _enum = value.EnumerateArray().Select(e => e.Clone()).ToArray();
                        break;
                    case "const":
                        _const = value.Clone();
                        break;
                    case "minimum":
                        RequireKind(value, JsonValueKind.Number, name);
                        _minimum = JsonNumber.From(value);
                        break;
                    case "maximum":
                        RequireKind(value, JsonValueKind.Number, name);
                        _maximum = JsonNumber.From(value);
                        break;
                    case "uniqueItems":
                        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            throw Fail("uniqueItems must be a boolean");
                        }

                        _uniqueItems = value.ValueKind == JsonValueKind.True;
                        break;
                    case "if":
                        _if = set.Compile(Id, child);
                        break;
                    case "then":
                        _then = set.Compile(Id, child);
                        break;
                    case "not":
                        _not = set.Compile(Id, child);
                        break;
                    case "allOf" or "anyOf" or "oneOf":
                        RequireKind(value, JsonValueKind.Array, name);
                        Node[] nodes = Enumerable.Range(0, value.GetArrayLength())
                            .Select(i => set.Compile(Id, $"{child}/{i.ToString(CultureInfo.InvariantCulture)}"))
                            .ToArray();
                        if (nodes.Length == 0)
                        {
                            throw Fail($"{name} must not be empty");
                        }

                        if (name == "allOf")
                        {
                            _allOf = nodes;
                        }
                        else if (name == "anyOf")
                        {
                            _anyOf = nodes;
                        }
                        else
                        {
                            _oneOf = nodes;
                        }

                        break;
                    case "dependentRequired":
                        RequireKind(value, JsonValueKind.Object, name);
                        _dependentRequired = value.EnumerateObject().Select(p => (p.Name, StringArray(p.Value, name))).ToList();
                        break;
                    default:
                        throw Fail($"keyword \"{name}\" has no implementation");
                }
            }

            if (_then is not null && _if is null)
            {
                throw Fail("then without if");
            }
        }

        public bool NeedsRef => _refText is not null && _ref is null;

        public void ResolveRef(SchemaSet set)
        {
            if (!NeedsRef || _refText is null)
            {
                return;
            }

            int hash = _refText.IndexOf('#', StringComparison.Ordinal);
            if (hash < 0)
            {
                throw Fail($"$ref \"{_refText}\" must have a JSON pointer fragment");
            }

            string target = hash == 0 ? Id : _refText[..hash];
            string fragment = _refText[(hash + 1)..];
            if (fragment.Contains('%', StringComparison.Ordinal))
            {
                throw Fail($"$ref \"{_refText}\" uses percent-encoding, which is not supported");
            }

            _ref = set.Compile(target, fragment);
        }

        // Returns true when valid. With errors == null it stops at the first failure.
        public bool Evaluate(JsonElement instance, string at, List<SchemaError>? errors)
        {
            if (_boolean is bool b)
            {
                return b || Report(errors, at, "is not allowed here (false schema)");
            }

            bool valid = true;
            if (_ref is not null)
            {
                valid &= _ref.Evaluate(instance, at, errors);
                if (!valid && errors is null)
                {
                    return false;
                }
            }

            if (_types is not null && !_types.Any(t => HasType(instance, t)))
            {
                return Report(errors, at, $"must be of type {string.Join(" or ", _types)}") && valid;
            }

            if (_enum is not null && !_enum.Any(e => JsonEquals(e, instance)))
            {
                valid = Report(errors, at, "is not one of the values the schema allows") && valid;
            }

            if (_const is JsonElement constant && !JsonEquals(constant, instance))
            {
                valid = Report(errors, at, $"must equal {constant.GetRawText()}") && valid;
            }

            if (!valid && errors is null)
            {
                return false;
            }

            switch (instance.ValueKind)
            {
                case JsonValueKind.Object:
                    valid = EvaluateObject(instance, at, errors) && valid;
                    break;
                case JsonValueKind.Array:
                    valid = EvaluateArray(instance, at, errors) && valid;
                    break;
                case JsonValueKind.String:
                    valid = EvaluateString(instance.GetString()!, at, errors) && valid;
                    break;
                case JsonValueKind.Number:
                    if (_minimum is JsonNumber minimum && JsonNumber.From(instance).CompareTo(minimum) < 0)
                    {
                        valid = Report(errors, at, $"must be at least {MinimumText(minimum)}") && valid;
                    }

                    if (_maximum is JsonNumber maximum && JsonNumber.From(instance).CompareTo(maximum) > 0)
                    {
                        valid = Report(errors, at, $"must be at most {MinimumText(maximum)}") && valid;
                    }

                    break;
                default:
                    break;
            }

            if (!valid && errors is null)
            {
                return false;
            }

            return EvaluateApplicators(instance, at, errors) && valid;
        }

        // See EvaluateTypedValues. visited stops a $ref loop that does not descend into the instance.
        public void CollectTypedValues(JsonElement instance, string at, List<SchemaError> errors, HashSet<(Node, string)> visited)
        {
            if (_boolean is not null || !visited.Add((this, at)))
            {
                return;
            }

            if (_types is not null && _types.Contains("integer") && instance.ValueKind == JsonValueKind.Number
                && JsonNumber.From(instance).IsInteger && !TypedValueRules.IsInt32Literal(instance))
            {
                ReportOnce(errors, at, TypedValueRules.IntegerMessage);
            }

            if (_format == "date-time" && instance.ValueKind == JsonValueKind.String
                && !TypedValueRules.IsDateTime(instance.GetString()!))
            {
                ReportOnce(errors, at, TypedValueRules.DateTimeMessage);
            }

            _ref?.CollectTypedValues(instance, at, errors, visited);
            foreach (Node node in (_allOf ?? []).Concat(_anyOf ?? []).Concat(_oneOf ?? []))
            {
                node.CollectTypedValues(instance, at, errors, visited);
            }

            _then?.CollectTypedValues(instance, at, errors, visited);
            if (instance.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty member in instance.EnumerateObject())
                {
                    Node? schema = _properties?.FirstOrDefault(p => string.Equals(p.Name, member.Name, StringComparison.Ordinal)).Schema
                        ?? _additional;
                    schema?.CollectTypedValues(member.Value, $"{at}/{Escape(member.Name)}", errors, visited);
                }
            }
            else if (instance.ValueKind == JsonValueKind.Array && _items is not null)
            {
                int index = 0;
                foreach (JsonElement item in instance.EnumerateArray())
                {
                    _items.CollectTypedValues(item, $"{at}/{index.ToString(CultureInfo.InvariantCulture)}", errors, visited);
                    index++;
                }
            }
        }

        private static void ReportOnce(List<SchemaError> errors, string at, string message)
        {
            if (!errors.Contains(new SchemaError(at, message)))
            {
                errors.Add(new SchemaError(at, message));
            }
        }

        private bool EvaluateApplicators(JsonElement instance, string at, List<SchemaError>? errors)
        {
            bool valid = true;
            if (_allOf is not null)
            {
                foreach (Node node in _allOf)
                {
                    valid = node.Evaluate(instance, at, errors) && valid;
                    if (!valid && errors is null)
                    {
                        return false;
                    }
                }
            }

            if (_anyOf is not null && !_anyOf.Any(n => n.Evaluate(instance, at, null)))
            {
                valid = Report(errors, at, "matches none of the allowed alternatives (anyOf)") && valid;
            }

            if (_oneOf is not null)
            {
                int matches = _oneOf.Count(n => n.Evaluate(instance, at, null));
                if (matches != 1)
                {
                    valid = Report(errors, at, string.Create(CultureInfo.InvariantCulture, $"matches {matches} of the alternatives; exactly one is required (oneOf)")) && valid;
                }
            }

            if (_not is not null && _not.Evaluate(instance, at, null))
            {
                valid = Report(errors, at, "matches a schema it must not match (not)") && valid;
            }

            if (_if is not null && _if.Evaluate(instance, at, null) && _then is not null)
            {
                valid = _then.Evaluate(instance, at, errors) && valid;
            }

            return valid;
        }

        private bool EvaluateObject(JsonElement instance, string at, List<SchemaError>? errors)
        {
            bool valid = true;
            if (_required is not null)
            {
                foreach (string name in _required)
                {
                    if (!instance.TryGetProperty(name, out _))
                    {
                        valid = Report(errors, at, $"is missing the required member \"{name}\"") && valid;
                        if (errors is null)
                        {
                            return false;
                        }
                    }
                }
            }

            if (_dependentRequired is not null)
            {
                foreach ((string name, string[] needs) in _dependentRequired)
                {
                    if (!instance.TryGetProperty(name, out _))
                    {
                        continue;
                    }

                    foreach (string need in needs)
                    {
                        if (!instance.TryGetProperty(need, out _))
                        {
                            valid = Report(errors, at, $"has \"{name}\" and so must also have \"{need}\" (dependentRequired)") && valid;
                            if (errors is null)
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            int position = 0;
            foreach (JsonProperty member in instance.EnumerateObject())
            {
                position++;
                Node? schema = null;
                if (_properties is not null)
                {
                    foreach ((string name, Node node) in _properties)
                    {
                        if (string.Equals(name, member.Name, StringComparison.Ordinal))
                        {
                            schema = node;
                            break;
                        }
                    }
                }

                if (schema is not null)
                {
                    valid = schema.Evaluate(member.Value, $"{at}/{Escape(member.Name)}", errors) && valid;
                }
                else if (_hasAdditional)
                {
                    // The member is not declared, so its name is document text: report at the object,
                    // by position, without quoting the name.
                    if (!_additional!.Evaluate(member.Value, at, null))
                    {
                        valid = Report(errors, at, string.Create(CultureInfo.InvariantCulture, $"has a member the schema does not allow (member {position} of the object)")) && valid;
                    }
                }

                if (!valid && errors is null)
                {
                    return false;
                }
            }

            return valid;
        }

        private bool EvaluateArray(JsonElement instance, string at, List<SchemaError>? errors)
        {
            bool valid = true;
            int length = instance.GetArrayLength();
            if (_minItems is int minItems && length < minItems)
            {
                valid = Report(errors, at, string.Create(CultureInfo.InvariantCulture, $"must have at least {minItems} item(s)"));
            }

            if (_uniqueItems)
            {
                for (int i = 1; i < length && (valid || errors is not null); i++)
                {
                    for (int j = 0; j < i; j++)
                    {
                        if (JsonEquals(instance[i], instance[j]))
                        {
                            valid = Report(errors, $"{at}/{i.ToString(CultureInfo.InvariantCulture)}", string.Create(CultureInfo.InvariantCulture, $"repeats item {j}; items must be unique (uniqueItems)")) && valid;
                            break;
                        }
                    }
                }
            }

            if (_items is not null)
            {
                int index = 0;
                foreach (JsonElement item in instance.EnumerateArray())
                {
                    valid = _items.Evaluate(item, $"{at}/{index.ToString(CultureInfo.InvariantCulture)}", errors) && valid;
                    if (!valid && errors is null)
                    {
                        return false;
                    }

                    index++;
                }
            }

            return valid;
        }

        private bool EvaluateString(string value, string at, List<SchemaError>? errors)
        {
            bool valid = true;
            if (_minLength is not null || _maxLength is not null)
            {
                int length = CodePointLength(value);
                if (_minLength is int min && length < min)
                {
                    valid = Report(errors, at, string.Create(CultureInfo.InvariantCulture, $"must be at least {min} character(s) long")) && valid;
                }

                if (_maxLength is int max && length > max)
                {
                    valid = Report(errors, at, string.Create(CultureInfo.InvariantCulture, $"must be at most {max} character(s) long")) && valid;
                }
            }

            if (_pattern is not null)
            {
                bool matched;
                try
                {
                    matched = _pattern.IsMatch(value);
                }
                catch (RegexMatchTimeoutException)
                {
                    matched = false; // fail closed
                }

                if (!matched)
                {
                    valid = Report(errors, at, $"does not match the schema pattern {EcmaPattern.Quote(_pattern.Source)}") && valid;
                }
            }

            return valid;
        }

        private static bool HasType(JsonElement instance, string type) => type switch
        {
            "object" => instance.ValueKind == JsonValueKind.Object,
            "array" => instance.ValueKind == JsonValueKind.Array,
            "string" => instance.ValueKind == JsonValueKind.String,
            "number" => instance.ValueKind == JsonValueKind.Number,
            "integer" => instance.ValueKind == JsonValueKind.Number && JsonNumber.From(instance).IsInteger,
            "boolean" => instance.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => instance.ValueKind == JsonValueKind.Null,
            _ => false,
        };

        private static string MinimumText(JsonNumber minimum) =>
            minimum.IsZero ? "0" : (minimum.Negative ? "-" : string.Empty) + "0." + minimum.Digits + "e" + minimum.Exponent.ToString(CultureInfo.InvariantCulture);

        private static bool Report(List<SchemaError>? errors, string at, string message)
        {
            errors?.Add(new SchemaError(at, message));
            return false;
        }

        private string TypeName(JsonElement value)
        {
            string? name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return name is not null && TypeNames.Contains(name) ? name : throw Fail("type must name a JSON Schema type");
        }

        private string[] StringArray(JsonElement value, string keyword)
        {
            RequireKind(value, JsonValueKind.Array, keyword);
            return value.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw Fail($"{keyword} must hold strings")).ToArray();
        }

        private int NonNegative(JsonElement value, string keyword) =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= 0 ? n : throw Fail($"{keyword} must be a non-negative integer");

        private void RequireKind(JsonElement value, JsonValueKind kind, string keyword)
        {
            if (value.ValueKind != kind)
            {
                throw Fail($"{keyword} must be a JSON {kind.ToString().ToLowerInvariant()}");
            }
        }

        private SchemaLoadException Fail(string reason) => new($"Schema {Id} at \"#{Pointer}\": {reason}.");
    }
}
