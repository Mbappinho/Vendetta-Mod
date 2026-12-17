using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;

namespace Vendetta.Native;

/// <summary>
/// Collections that Newtonsoft.Json builds by reflection but that no property of a rooted type names
/// directly (a list inside a dictionary, the top-level dictionary of a small file). NativeAOT drops their
/// constructors unless something asks for them: each attribute below keeps one. vd_selftest loads the data,
/// writes a save and reads it back in the native library, so a missing type fails the build's tests.
/// </summary>
internal static class JsonTypes
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<string>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<int>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, string>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, double>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, List<string>>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, JObject>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, JToken>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, NamePool>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, TauntTone>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<TauntLine>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<FactionDefinition>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<MemoryEntry>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<RankDefinition>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<Rival>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<Rumor>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<Scar>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(List<TraitDefinition>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(SortedDictionary<string, FactionState>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(SortedDictionary<string, RngStreamState>))]
    public static void Keep()
    {
    }
}
