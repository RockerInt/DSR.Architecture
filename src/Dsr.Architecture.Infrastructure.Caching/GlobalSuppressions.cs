using System.Diagnostics.CodeAnalysis;

// CA1051 (visible instance fields): existing public/protected fields are part of the
// public surface (consumers read or derive from them). Converting them to properties
// is an L3 break (CLAUDE.md §B, §C.3), so only these existing members are suppressed.
// New code is still checked.
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Caching.MultiLayer.MultiLayerCacheStats.L1Hits")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Caching.MultiLayer.MultiLayerCacheStats.L1Misses")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Caching.MultiLayer.MultiLayerCacheStats.L2Hits")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Caching.MultiLayer.MultiLayerCacheStats.L2Misses")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Caching.MultiLayer.MultiLayerCacheStats.L1Repopulations")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Caching.MultiLayer.MultiLayerCacheStats.TotalRequests")]
