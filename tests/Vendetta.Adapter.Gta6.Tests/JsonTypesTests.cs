using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Vendetta.Core.Data;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Persistence;
using Vendetta.Native;
using Xunit;

namespace Vendetta.Adapter.Gta6.Tests;

/// <summary>
/// Every collection that Newtonsoft.Json may have to build while reading the data, the config or a save must
/// be kept by <see cref="JsonTypes"/>, or the native library fails to read it (NativeAOT drops constructors
/// nothing names). This walks the files' types the way the serializer does and lists what is missing.
/// </summary>
public class JsonTypesTests
{
    private static readonly Type[] Roots =
    {
        typeof(FactionFile), typeof(TraitFile), typeof(NameFile), typeof(BalanceFile), typeof(BalanceSettings), typeof(TauntFile),
        typeof(SaveFile), typeof(Gta6Config), typeof(Dictionary<string, string>),
    };

    [Fact]
    public void Every_collection_read_from_json_is_kept_for_native_code()
    {
        var kept = new HashSet<Type>(typeof(JsonTypes).GetMethod(nameof(JsonTypes.Keep))!
            .GetCustomAttributes<DynamicDependencyAttribute>()
            .Select(a => a.Type!)
            .Where(t => t != null));

        var needed = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<Type>();
        foreach (Type root in Roots)
        {
            Walk(root, seen, type =>
            {
                needed.Add(Name(type));
                if (!kept.Contains(type))
                {
                    missing.Add(Name(type));
                }
            });
        }

        var extra = kept.Select(Name).Where(n => !needed.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "Add to JsonTypes.Keep: " + string.Join(", ", missing));
        Assert.True(extra.Count == 0, "Inutiles dans JsonTypes.Keep : " + string.Join(", ", extra));
        Assert.True(needed.Count > 5, "the walk only found " + needed.Count + " collections");
    }

    private static void Walk(Type type, HashSet<Type> seen, Action<Type> collection)
    {
        if (!seen.Add(type) || type.IsPrimitive || type.IsEnum || type == typeof(string) || type.IsArray && Walk2(type.GetElementType()!, seen, collection))
        {
            return;
        }

        Type? underlying = Nullable.GetUnderlyingType(type);
        if (underlying != null)
        {
            Walk(underlying, seen, collection);
            return;
        }

        if (type.IsGenericType && type.Namespace != null && type.Namespace.StartsWith("System.Collections", StringComparison.Ordinal))
        {
            collection(Concrete(type));
            foreach (Type argument in type.GetGenericArguments())
            {
                Walk(argument, seen, collection);
            }

            return;
        }

        if (type.Namespace == null || !type.Namespace.StartsWith("Vendetta", StringComparison.Ordinal))
        {
            return;
        }

        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (PropertyInfo property in type.GetProperties(all))
        {
            bool visible = property.GetMethod?.IsPublic == true || property.IsDefined(typeof(JsonPropertyAttribute));
            if (visible && !property.IsDefined(typeof(JsonIgnoreAttribute)) && property.GetIndexParameters().Length == 0)
            {
                Walk(property.PropertyType, seen, collection);
            }
        }

        foreach (FieldInfo field in type.GetFields(all))
        {
            if ((field.IsPublic || field.IsDefined(typeof(JsonPropertyAttribute))) && !field.IsDefined(typeof(JsonIgnoreAttribute)))
            {
                Walk(field.FieldType, seen, collection);
            }
        }
    }

    private static bool Walk2(Type element, HashSet<Type> seen, Action<Type> collection)
    {
        Walk(element, seen, collection);
        return true;
    }

    /// <summary>The class the serializer builds for an interface (IReadOnlyList&lt;T&gt; becomes List&lt;T&gt;...).</summary>
    private static Type Concrete(Type type)
    {
        if (!type.IsInterface)
        {
            return type;
        }

        Type[] arguments = type.GetGenericArguments();
        Type definition = type.GetGenericTypeDefinition();
        if (arguments.Length == 2)
        {
            return typeof(Dictionary<,>).MakeGenericType(arguments);
        }

        return definition == typeof(ISet<>) ? typeof(HashSet<>).MakeGenericType(arguments) : typeof(List<>).MakeGenericType(arguments);
    }

    private static string Name(Type type) => type.IsGenericType
        ? type.Name.Substring(0, type.Name.IndexOf('`')) + "<" + string.Join(", ", type.GetGenericArguments().Select(Name)) + ">"
        : type.Name;
}
