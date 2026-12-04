using System.Reflection;
using System.Runtime.Loader;
using FluentAssertions;
using FluentValidation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application.Tests.Infrastructure;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Readme;

/// <summary>
/// FS-DR-MEDIATR (DX-03, C-4): the marked C# blocks of the Application README section "Use cases, handlers and
/// dispatch" compile verbatim, together, and run through the real MS.DI container. The before/after
/// <c>AddDsrApplication</c> ordering claim is asserted by dispatch.
/// </summary>
public sealed class ApplicationReadmeSnippetTests
{
    private const string Heading = "## Use cases, handlers and dispatch";
    private const string Source = "Dsr.Architecture.Application/README.md";
    private const int ExpectedBlocks = 4;

    private static string Markdown => File.ReadAllText(ReleaseNotesSnippetExtractor.ApplicationReadmePath());

    [Fact]
    [Trait("Category", "Integration")]
    public void Readme_Blocks_Compile_Verbatim_With_Zero_Errors()
    {
        var snippets = ReleaseNotesSnippetExtractor.Extract(Markdown, Source, Heading);
        snippets.Should().HaveCount(ExpectedBlocks);

        var errors = CompileBlocks(snippets, out _);

        errors.Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Readme_Registration_Runs_Through_The_Real_Container_And_Dispatches()
    {
        using var compiled = CompiledReadme.Load(Markdown);
        var invoiceId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var services = new ServiceCollection();
        services.AddLogging();
        compiled.AddBilling(services);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var result = await compiled.SendGetInvoiceAsync(provider, invoiceId);

        result.IsSuccess.Should().BeTrue();
        var invoice = ((IResult<object>)result).Value!;
        invoice.GetType().GetProperty("Id")!.GetValue(invoice).Should().Be(invoiceId);
        invoice.GetType().GetProperty("Total")!.GetValue(invoice).Should().Be(10m);
        services.Should().Contain(d =>
            d.ServiceType == typeof(IUseCaseBehavior<,>)
            && d.ImplementationType!.Name.StartsWith("TimingBehavior", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Behavior_Registered_Before_AddDsrApplication_Runs_Outermost_And_After_Runs_Innermost()
    {
        using var compiled = CompiledReadme.Load(Markdown);

        // Validator passes: outermost (before) -> Validation -> ... -> innermost (after) -> handler.
        var passing = await RunAsync(compiled, validatorPasses: true);
        passing.Should().Equal("before", "validator", "after");

        // Validator fails: the "before" behavior still ran (outermost, ahead of Validation);
        // the "after" behavior never ran (innermost, behind Validation's short circuit).
        var failing = await RunAsync(compiled, validatorPasses: false);
        failing.Should().Equal("before", "validator");
    }

    private static async Task<IReadOnlyList<string>> RunAsync(CompiledReadme compiled, bool validatorPasses)
    {
        var recorder = new OrderRecorder(validatorPasses);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(recorder);
        services.AddScoped(typeof(IValidator<>), typeof(RecordingValidator<>));

        services.AddTransient(typeof(IUseCaseBehavior<,>), typeof(BeforeBehavior<,>));
        compiled.AddBilling(services);
        services.AddTransient(typeof(IUseCaseBehavior<,>), typeof(AfterBehavior<,>));

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        await compiled.SendGetInvoiceAsync(provider, Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));

        return recorder.Entries;
    }

    private static IReadOnlyList<string> CompileBlocks(IReadOnlyList<ReleaseNotesSnippet> snippets, out byte[]? assemblyBytes)
    {
        var trees = snippets
            .Where(s => s.Kind == ReleaseNotesSnippetKind.After)
            .Select(s => CSharpSyntaxTree.ParseText(s.Code, new CSharpParseOptions(LanguageVersion.Latest)))
            .ToList();
        trees.Should().NotBeEmpty("a lost marker must not silently skip the compile check");

        var compilation = CSharpCompilation.Create(
            "ApplicationReadmeSnippets",
            trees,
            BuildReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        assemblyBytes = emit.Success ? stream.ToArray() : null;
        return emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
    }

    private static List<MetadataReference> BuildReferences()
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not available.");

        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(path).StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();

        foreach (var location in new[]
        {
            typeof(DependencyInjection).Assembly.Location,
            typeof(Outcome<>).Assembly.Location,
        })
        {
            if (!references.OfType<PortableExecutableReference>().Any(r => r.FilePath == location))
            {
                references.Add(MetadataReference.CreateFromFile(location));
            }
        }

        return references;
    }

    /// <summary>The README blocks compiled into a collectible load context that is unloaded on dispose.</summary>
    private sealed class CompiledReadme : IDisposable
    {
        private readonly AssemblyLoadContext _context;
        private readonly Assembly _assembly;

        private CompiledReadme(AssemblyLoadContext context, Assembly assembly)
        {
            _context = context;
            _assembly = assembly;
        }

        public static CompiledReadme Load(string markdown)
        {
            var errors = CompileBlocks(ReleaseNotesSnippetExtractor.Extract(markdown, Source, Heading), out var bytes);
            errors.Should().BeEmpty();

            var context = new AssemblyLoadContext("application-readme", isCollectible: true);
            try
            {
                using var stream = new MemoryStream(bytes!);
                return new CompiledReadme(context, context.LoadFromStream(stream));
            }
            catch
            {
                context.Unload();
                throw;
            }
        }

        public void AddBilling(IServiceCollection services)
        {
            var registration = _assembly.GetType("Contoso.Billing.BillingRegistration", throwOnError: true)!;
            var method = registration.GetMethod("AddBilling", BindingFlags.Public | BindingFlags.Static)!;
            method.Invoke(null, [services, new ConfigurationBuilder().Build()]).Should().BeSameAs(services);
        }

        public async Task<IResult> SendGetInvoiceAsync(IServiceProvider provider, Guid invoiceId)
        {
            var useCaseType = _assembly.GetType("Contoso.Billing.GetInvoice", throwOnError: true)!;
            var dtoType = _assembly.GetType("Contoso.Billing.InvoiceDto", throwOnError: true)!;
            var responseType = typeof(Outcome<>).MakeGenericType(dtoType);
            var useCase = Activator.CreateInstance(useCaseType, invoiceId)!;

            using var scope = provider.CreateScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>();
            var send = typeof(IUseCaseDispatcher).GetMethod(nameof(IUseCaseDispatcher.SendAsync))!
                .MakeGenericMethod(responseType);
            var task = (Task)send.Invoke(dispatcher, [useCase, CancellationToken.None])!;
            await task.ConfigureAwait(false);
            return (IResult)task.GetType().GetProperty("Result")!.GetValue(task)!;
        }

        public void Dispose() => _context.Unload();
    }

    private sealed class OrderRecorder(bool validatorPasses)
    {
        private readonly List<string> _entries = [];

        public bool ValidatorPasses { get; } = validatorPasses;

        public IReadOnlyList<string> Entries => _entries;

        public void Record(string entry) => _entries.Add(entry);
    }

    private sealed class RecordingValidator<T>(OrderRecorder recorder) : AbstractValidator<T>
    {
        public override FluentValidation.Results.ValidationResult Validate(ValidationContext<T> context)
        {
            recorder.Record("validator");
            return recorder.ValidatorPasses
                ? new FluentValidation.Results.ValidationResult()
                : new FluentValidation.Results.ValidationResult(
                    [new FluentValidation.Results.ValidationFailure("InvoiceId", "invalid")]);
        }

        public override Task<FluentValidation.Results.ValidationResult> ValidateAsync(
            ValidationContext<T> context, CancellationToken cancellation = default) =>
            Task.FromResult(Validate(context));
    }

    private sealed class BeforeBehavior<TUseCase, TResponse>(OrderRecorder recorder) : IUseCaseBehavior<TUseCase, TResponse>
        where TUseCase : IUseCase<TResponse>
        where TResponse : IResult
    {
        public Task<TResponse> HandleAsync(
            TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
        {
            recorder.Record("before");
            return next(cancellationToken);
        }
    }

    private sealed class AfterBehavior<TUseCase, TResponse>(OrderRecorder recorder) : IUseCaseBehavior<TUseCase, TResponse>
        where TUseCase : IUseCase<TResponse>
        where TResponse : IResult
    {
        public Task<TResponse> HandleAsync(
            TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
        {
            recorder.Record("after");
            return next(cancellationToken);
        }
    }
}
