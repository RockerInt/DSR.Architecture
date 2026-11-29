// Fixture surface for the release self-test. The variant is chosen with
// -p:DefineConstants=<VARIANT>; BASE is the build with no symbol defined.
//   INTERNAL_ONLY       private method body differs: bytes differ, public API identical
//   API_CHANGED         adds a public method
//   OBSOLETE_ADDED      marks Compute [Obsolete]
//   DEFAULT_CHANGED     changes the default of Compute(y)
//   CONSTRAINT_CHANGED  adds new() to the generic constraint of Make<T>
//   ENUM_VALUE_CHANGED  changes the value of Shade.Dark
// Nullability variants add the Registry class and differ from each other only in nullable
// annotations (return, parameter, property, generic arguments around a value type):
//   NULL_ANNOTATED      every reference position is annotated (string?)
//   NULL_NONNULL        every reference position is not annotated (string)
//   NULL_OBLIVIOUS      the same members in a '#nullable disable' region (oblivious)
// Mixed-nullability variants add MixedRegistry (non-uniform multi-byte NullableAttribute
// arrays: Func<int?, string, string?, string>, tuple, arrays, nested and mixed generics) and IndexedRegistry
// (a type context that is not annotated, and an annotated indexer whose getter carries its own
// NullableContext). They differ from each other in one inner position per member:
//   NULL_MIXED_A        the baseline annotations
//   NULL_MIXED_B        changes exactly one inner position in every mixed member and in the
//                       indexer's first parameter
//   NULL_MIXED_ONE      equals A except the value argument of Dictionary<string, string?>
using System;
using System.Collections.Generic;

namespace FixtureLib;

public enum Shade
{
    Light = 1,
#if ENUM_VALUE_CHANGED
    Dark = 4,
#else
    Dark = 3,
#endif
}

public class Widget
{
#if OBSOLETE_ADDED
    [Obsolete("Use Compute2.", false)]
#endif
    public int Compute(
        int x,
#if DEFAULT_CHANGED
        int y = 7)
#else
        int y = 5)
#endif
    {
        return x + y + Secret();
    }

#if CONSTRAINT_CHANGED
    public T? Make<T>() where T : class, new()
#else
    public T? Make<T>() where T : class
#endif
    {
        return default;
    }

#if API_CHANGED
    public string Extra() => "extra";
#endif

    private int Secret()
    {
#if INTERNAL_ONLY
        return 43;
#else
        return 42;
#endif
    }
}

#if NULL_OBLIVIOUS
#nullable disable
#endif
#if NULL_ANNOTATED || NULL_NONNULL || NULL_OBLIVIOUS
public class Registry
{
#if NULL_ANNOTATED
    public string? Name { get; set; }

    public string? Lookup(string? key) => key;

    public Dictionary<int, string?>? Group(List<string?>? items, Dictionary<int, string?>? map) => map;
#else
    public string Name { get; set; } = string.Empty;

    public string Lookup(string key) => key;

    public Dictionary<int, string> Group(List<string> items, Dictionary<int, string> map) => map;
#endif
}
#endif
#if NULL_OBLIVIOUS
#nullable restore
#endif

#if NULL_MIXED_A || NULL_MIXED_B || NULL_MIXED_ONE
#nullable enable
public class MixedRegistry
{
#if NULL_MIXED_B
    public Func<int?, string?, string?, string> Transform() => (_, _, _) => string.Empty;

    public (string?, string?) Pair { get; set; }

    public string[]? ArrayOne { get; set; }

    public string?[]? ArrayTwo { get; set; }

    public string?[] ArrayThree { get; set; } = [];

    public Dictionary<string, List<string>> Nested { get; set; } = new();

    public Dictionary<string, string> Mixed { get; set; } = new();
#else
    public Func<int?, string, string?, string> Transform() => (_, _, _) => string.Empty;

    public (string, string?) Pair { get; set; }

    public string?[] ArrayOne { get; set; } = [];

    public string[]? ArrayTwo { get; set; }

    public string?[]? ArrayThree { get; set; }

    public Dictionary<string, List<string?>> Nested { get; set; } = new();
#if NULL_MIXED_ONE
    public Dictionary<string, string> Mixed { get; set; } = new();
#else
    public Dictionary<string, string?> Mixed { get; set; } = new();
#endif
#endif
}

public class IndexedRegistry
{
    public string Name { get; set; } = string.Empty;

    public string Echo(string value) => value;

    public string Join(string left, string right) => left + right;

#if NULL_MIXED_B
    public string? this[string key, string? other] => other;
#else
    public string? this[string? key, string? other] => other;
#endif
}
#nullable restore
#endif
