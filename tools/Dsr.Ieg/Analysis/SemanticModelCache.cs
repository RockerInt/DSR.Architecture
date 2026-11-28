using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Dsr.Ieg.Analysis;

public sealed class SemanticModelCache
{
    private readonly Solution _solution;
    private readonly ConcurrentDictionary<DocumentId, SemanticModel?> _cache = new();

    public SemanticModelCache(Solution solution) => _solution = solution;

    public Solution Solution => _solution;

    public async Task<SemanticModel?> GetAsync(Document doc, CancellationToken ct)
    {
        if (_cache.TryGetValue(doc.Id, out var cached)) return cached;
        var sm = await doc.GetSemanticModelAsync(ct).ConfigureAwait(false);
        _cache[doc.Id] = sm;
        return sm;
    }
}
