using System.Text.Json.Serialization;
using PrTooling.Core.Json;

namespace PrTooling.Core.Model;

/// <summary>Schema <c>$defs/side</c>. Base is the old side of the diff, head the new side (README §2).</summary>
[JsonConverter(typeof(SideConverter))]
public enum Side
{
    Base,
    Head,
}

/// <summary>Schema <c>$defs/changeKind</c>.</summary>
[JsonConverter(typeof(ChangeKindConverter))]
public enum ChangeKind
{
    Add,
    Delete,
    Modify,
    Move,
    Rename,
}

/// <summary>
/// Schema <c>$defs/changeClass</c>. A change without a class is unclassified, and consumers MUST
/// treat it as <see cref="Significant"/> (README §5).
/// </summary>
[JsonConverter(typeof(ChangeClassConverter))]
public enum ChangeClass
{
    Significant,
    Supporting,
    Trivial,
}

/// <summary>Schema <c>$defs/actor/properties/kind</c>.</summary>
[JsonConverter(typeof(ActorKindConverter))]
public enum ActorKind
{
    Human,
    Agent,
}

/// <summary>Schema <c>$defs/producer/properties/kind</c>.</summary>
[JsonConverter(typeof(ProducerKindConverter))]
public enum ProducerKind
{
    Author,
    RetroAuthor,
    Tool,
}
