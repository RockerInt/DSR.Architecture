using System.Diagnostics.CodeAnalysis;

// CA1051 (visible instance fields): existing public/protected fields are part of the
// public surface (consumers read or derive from them). Converting them to properties
// is an L3 break (CLAUDE.md §B, §C.3), so only these existing members are suppressed.
// New code is still checked.
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperDbContext._connection")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperDbContext._transaction")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperReadRepository`3.Context")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperReadRepository`3.Evaluator")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperReadRepository`3.Logger")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperWriteRepository`3.Context")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperWriteRepository`3.SqlBuilder")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperWriteRepository`3.BaseSqlBuilder")]
[assembly: SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Existing public surface; L3 to change.", Scope = "member", Target = "~F:Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperWriteRepository`3.Logger")]
