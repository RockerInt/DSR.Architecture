using Dsr.Ieg.Model;

namespace Dsr.Ieg.Mapping;

public readonly record struct SignalSet(
    bool HasDirectCall,
    bool HasTransitiveCall,
    bool HasNamespaceProx,
    bool HasProjectLinkage,
    bool HasNameSimilarity);

public static class ConfidenceModel
{
    public const double W_DirectCall = 0.5;
    public const double W_TransitiveCall = 0.3;
    public const double W_NamespaceProx = 0.1;
    public const double W_ProjectLinkage = 0.1;
    public const double W_NameSimilarity = 0.1;

    public const double T_High = 0.75;
    public const double T_Medium = 0.50;
    public const double T_Low = 0.25;

    public static (double score, ConfidenceTier tier) Score(SignalSet s)
    {
        double raw =
            (s.HasDirectCall ? W_DirectCall : 0) +
            (s.HasTransitiveCall ? W_TransitiveCall : 0) +
            (s.HasNamespaceProx ? W_NamespaceProx : 0) +
            (s.HasProjectLinkage ? W_ProjectLinkage : 0) +
            (s.HasNameSimilarity ? W_NameSimilarity : 0);

        double clamped = raw < 0 ? 0 : raw > 1 ? 1 : raw;

        ConfidenceTier tier =
            clamped >= T_High ? ConfidenceTier.HIGH :
            clamped >= T_Medium ? ConfidenceTier.MEDIUM :
            clamped >= T_Low ? ConfidenceTier.LOW :
                                ConfidenceTier.NONE;

        return (clamped, tier);
    }

    public static IReadOnlyList<string> SignalNames(SignalSet s)
    {
        var list = new List<string>(5);
        if (s.HasDirectCall) list.Add("E5");
        if (s.HasTransitiveCall) list.Add("E5b");
        if (s.HasNamespaceProx) list.Add("namespace");
        if (s.HasProjectLinkage) list.Add("project");
        if (s.HasNameSimilarity) list.Add("name");
        return list;
    }
}
