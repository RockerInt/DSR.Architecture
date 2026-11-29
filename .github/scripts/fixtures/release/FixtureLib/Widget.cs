// Fixture surface for the release self-test. The variant is chosen with
// -p:DefineConstants=<VARIANT>; BASE is the build with no symbol defined.
//   INTERNAL_ONLY       private method body differs: bytes differ, public API identical
//   API_CHANGED         adds a public method
//   OBSOLETE_ADDED      marks Compute [Obsolete]
//   DEFAULT_CHANGED     changes the default of Compute(y)
//   CONSTRAINT_CHANGED  adds new() to the generic constraint of Make<T>
//   ENUM_VALUE_CHANGED  changes the value of Shade.Dark
using System;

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
