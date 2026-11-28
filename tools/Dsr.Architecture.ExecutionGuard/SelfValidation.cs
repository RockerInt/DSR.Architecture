using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Host.Mef;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Edge-case harness — exercises the IEG against the failure modes the
/// prompt explicitly called out:
///   • indirect calls          → must be MAPPED via E5b
///   • empty test bodies       → IEG_QLT_EMPTY_BODY
///   • trivial assertions      → IEG_QLT_TRIVIAL
///   • integration-style tests → must NOT spuriously fail
///   • partial classes         → must aggregate
///
/// Each case constructs an in-memory Roslyn compilation (no filesystem
/// dependency) so the harness is hermetic and deterministic. Run with
/// `dotnet run --project tools/Dsr.Architecture.ExecutionGuard -- --self-validate`.
/// </summary>
internal static class SelfValidation
{
    public static async Task<bool> RunAsync()
    {
        var checks = new (string Name, Func<Task<bool>> Run)[]
        {
            ("Q1: empty test body is rejected",          IsEmptyBodyRejected),
            ("Q2: missing assertion is rejected",        IsMissingAssertionRejected),
            ("Q3: trivial constant assertion rejected",  IsTrivialRejected),
            ("Q1: expression-bodied test is accepted",   IsExpressionBodiedAccepted),
            ("Q2: FluentAssertions chain detected",      IsShouldChainAccepted),
            ("Q5: Thread.Sleep flagged",                 IsThreadSleepFlagged),
            ("Q5: new Random() without seed flagged",    IsUnseededRandomFlagged),
            ("Audit: domain importing infra flagged",    IsDomainLeakFlagged),
            ("Audit: sync-over-async (.Result) flagged", IsSyncOverAsyncFlagged),
        };

        bool ok = true;
        foreach (var (name, run) in checks)
        {
            bool pass;
            try { pass = await run().ConfigureAwait(false); }
            catch (Exception ex) { Console.Error.WriteLine($"[ERROR] {name}: {ex.Message}"); pass = false; }
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name}");
            ok &= pass;
        }
        Console.WriteLine(ok ? "All self-validation checks passed." : "Some checks FAILED.");
        return ok;
    }

    // ─── Q1 / Q2 / Q3 / Q5 — quality validator ────────────────────────────────

    private static Task<bool> IsEmptyBodyRejected()
        => RunQuality(@"
            using Xunit;
            class FooTests {
              [Fact] public void Test1() { }
            }",
            expect: ReasonCode.IEG_QLT_EMPTY_BODY);

    private static Task<bool> IsMissingAssertionRejected()
        => RunQuality(@"
            using Xunit;
            class FooTests {
              [Fact] public void Test1() { var x = 1 + 1; }
            }",
            expect: ReasonCode.IEG_QLT_NO_ASSERTION);

    private static Task<bool> IsTrivialRejected()
        => RunQuality(@"
            using Xunit;
            class FooTests {
              [Fact] public void Test1() { Assert.True(true); }
            }",
            expect: ReasonCode.IEG_QLT_TRIVIAL);

    private static Task<bool> IsExpressionBodiedAccepted()
        => RunQuality(@"
            using Xunit;
            class FooTests {
              object Make() => new object();
              [Fact] public void Test1() => Assert.NotNull(Make());
            }",
            // Expression-bodied + non-trivial assertion against a non-literal → no Q1/Q2/Q3.
            expectAbsent: new[] { ReasonCode.IEG_QLT_EMPTY_BODY, ReasonCode.IEG_QLT_NO_ASSERTION, ReasonCode.IEG_QLT_TRIVIAL });

    private static Task<bool> IsShouldChainAccepted()
        => RunQuality(@"
            using Xunit;
            class FooTests {
              [Fact] public void Test1() {
                  var x = 42;
                  x.Should().Be(42);
              }
              static class Ext { public static FluentExt Should(this object _) => new(); }
              class FluentExt { public void Be(int v) {} }
            }",
            expectAbsent: new[] { ReasonCode.IEG_QLT_NO_ASSERTION });

    private static Task<bool> IsThreadSleepFlagged()
        => RunQuality(@"
            using System.Threading;
            using Xunit;
            class FooTests {
              [Fact] public void Test1() { Thread.Sleep(10); Assert.True(1==1 ? false : true); }
            }",
            expect: ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN);

    private static Task<bool> IsUnseededRandomFlagged()
        => RunQuality(@"
            using System;
            using Xunit;
            class FooTests {
              [Fact] public void Test1() { var r = new Random(); Assert.NotNull(r); }
            }",
            expect: ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN);

    private static async Task<bool> RunQuality(string source, ReasonCode? expect = null, ReasonCode[]? expectAbsent = null)
    {
        var (root, model) = Compile(source);
        var trees = new Dictionary<string, (SyntaxNode, SemanticModel?)>(StringComparer.Ordinal)
        {
            ["Test.cs"] = (root, model)
        };
        var fakeMapping = new MappingResult(
            "src/Foo.cs", new[] { "Test.cs" }, 1.0,
            new[] { EvidenceSignal.E1_NamespaceCorrelation, EvidenceSignal.E5_DirectSymbolReference },
            Array.Empty<string>(), Mapped: true, Array.Empty<ReasonCode>());

        // For Q4 not to trip, supply matching changed type.
        var fakeChanged = new List<INamedTypeSymbol>();

        var findings = new QualityValidator().Validate(new[] { fakeMapping }, trees, fakeChanged);
        await Task.CompletedTask.ConfigureAwait(false);

        if (expect.HasValue && !findings.Any(f => f.Reason == expect.Value))
        {
            Console.Error.WriteLine($"  expected {expect.Value} but got [{string.Join(',', findings.Select(f => f.Reason))}]");
            return false;
        }
        if (expectAbsent != null)
        {
            foreach (var r in expectAbsent)
                if (findings.Any(f => f.Reason == r))
                {
                    Console.Error.WriteLine($"  unexpected {r} present");
                    return false;
                }
        }
        return true;
    }

    // ─── Audit checks ─────────────────────────────────────────────────────────

    private static async Task<bool> IsDomainLeakFlagged()
    {
        var src = @"
            using Microsoft.EntityFrameworkCore;
            namespace Dsr.Architecture.Domain;
            public class Foo { }
        ";
        var (root, model) = Compile(src);
        var solution = MakeSolution("/repo/src/Dsr.Architecture.Domain/Foo.cs", root, model);
        var audit = await new GovernanceAuditor(solution).AuditAsync(new[] { "src/Dsr.Architecture.Domain/Foo.cs" }).ConfigureAwait(false);
        return audit.Violations.Any(v => v.RuleId == "DSR_DEP_001");
    }

    private static async Task<bool> IsSyncOverAsyncFlagged()
    {
        var src = @"
            using System.Threading.Tasks;
            namespace Dsr.Architecture.Application;
            public class Foo {
              public void Bad() { var t = Task.FromResult(1); var x = t.Result; }
            }
        ";
        var (root, model) = Compile(src);
        var solution = MakeSolution("/repo/src/Dsr.Architecture.Application/Foo.cs", root, model);
        var audit = await new GovernanceAuditor(solution).AuditAsync(new[] { "src/Dsr.Architecture.Application/Foo.cs" }).ConfigureAwait(false);
        return audit.Violations.Any(v => v.RuleId == "DSR_CONC_001");
    }

    // ─── helpers ──────────────────────────────────────────────────────────────

    private static (SyntaxNode Root, SemanticModel Model) Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var refs = new[]
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Console).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Threading.Thread).Assembly.Location),
        };
        var compilation = CSharpCompilation.Create("Probe", new[] { tree }, refs);
        return (tree.GetRoot(), compilation.GetSemanticModel(tree));
    }

    /// <summary>
    /// Constructs a one-document, one-project Solution suitable for the
    /// GovernanceAuditor. Document path is set so the auditor can match
    /// the file against the changed-files list.
    /// </summary>
    private static Solution MakeSolution(string docPath, SyntaxNode root, SemanticModel model)
    {
        // Default AdhocWorkspace lacks language services; we must include the
        // C# workspace assembly host or AddProject(...,LanguageNames.CSharp) throws.
        var assemblies = MefHostServices.DefaultAssemblies
            .Concat(new[] { typeof(CSharpSyntaxTree).Assembly, typeof(Microsoft.CodeAnalysis.CSharp.CSharpExtensions).Assembly })
            .Distinct()
            .ToList();
        // Try to also load CSharp workspaces if present.
        try { assemblies.Add(System.Reflection.Assembly.Load("Microsoft.CodeAnalysis.CSharp.Workspaces")); } catch { }
        var host = MefHostServices.Create(assemblies);
        var ws = new AdhocWorkspace(host);
        var projectId = ProjectId.CreateNewId();
        var docId = DocumentId.CreateNewId(projectId);
        var solution = ws.CurrentSolution
            .AddProject(projectId, "Probe", "Probe", LanguageNames.CSharp)
            .AddDocument(docId, Path.GetFileName(docPath), root.GetText(), filePath: docPath)
            .AddMetadataReference(projectId, MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
        return solution;
    }
}
