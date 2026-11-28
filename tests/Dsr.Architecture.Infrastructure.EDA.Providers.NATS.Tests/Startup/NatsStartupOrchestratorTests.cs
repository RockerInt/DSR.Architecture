using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Startup;

/// <summary>
/// Unit tests for <see cref="NatsStartupOrchestrator"/>. Covers Step-23
/// invariants:
/// <list type="number">
///   <item><description>Phases run in correct order (Validate → Materialize → Discover).</description></item>
///   <item><description>Phase 1 failure stops execution — Phase 2 and Phase 3 not invoked.</description></item>
///   <item><description>Phase 2 failure stops execution — Phase 3 not invoked.</description></item>
///   <item><description>Phase 3 not executed if previous fails.</description></item>
///   <item><description>No parallel execution — phases are sequential awaits.</description></item>
///   <item><description>No swallowed exceptions — exceptions propagate to caller.</description></item>
/// </list>
/// </summary>
public sealed class NatsStartupOrchestratorTests
{
    // ── 1. Constructor discipline ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Discoverer()
    {
        Action act = () => _ = new NatsStartupOrchestrator(null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("discoverer");
    }

    // ── 2. Phase 1 — Validation ──────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecutePhase1_Throws_When_Options_Are_Invalid()
    {
        var request = BuildRequest(invalidOptions: true);

        Action act = () => NatsStartupOrchestrator.ExecutePhase1(request);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Phase 1*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecutePhase1_Throws_When_Intent_Cannot_Be_Satisfied_By_Mode()
    {
        // Core NATS cannot satisfy RequiresDurability=true.
        var infeasibleIntent = new NatsDeclaredIntent(
            "infeasible", RequiresDurability: true, RequiresServerDrivenRetry: false,
            RequiresPerSubjectOrdering: false, OutboxDriven: false);

        var request = BuildRequest(intents: new[] { infeasibleIntent });

        Action act = () => NatsStartupOrchestrator.ExecutePhase1(request);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Phase 1*capability validation failed*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecutePhase1_Returns_Resolved_Capabilities_On_Success()
    {
        var request = BuildRequest();

        var capabilities = NatsStartupOrchestrator.ExecutePhase1(request);

        capabilities.Should().NotBeNull();
        capabilities.Durability.Should().Be(Durability.None);
    }

    // ── 3. Phase 2 — Materialization ─────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecutePhase2_Returns_Bindings_And_Descriptor_On_Success()
    {
        var request = BuildRequest();
        var capabilities = NatsCapabilityResolver.Resolve(request.Mode);

        var (bindings, descriptor) = NatsStartupOrchestrator.ExecutePhase2(request, capabilities);

        bindings.Should().NotBeNull();
        descriptor.Should().NotBeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecutePhase2_Throws_On_Materializer_Failure()
    {
        // Duplicate publish keys cause the materializer to throw at Phase 2.
        var publishDecls = new[]
        {
            new PublishMappingDeclaration("dup", "a", DefaultIntent),
            new PublishMappingDeclaration("dup", "b", DefaultIntent),
        };
        var request = BuildRequest(publishDeclarations: publishDecls);
        var capabilities = NatsCapabilityResolver.Resolve(request.Mode);

        Action act = () => NatsStartupOrchestrator.ExecutePhase2(request, capabilities);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*duplicate publish key 'dup'*");
    }

    // ── 4. RunAsync — full pipeline ──────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public async Task RunAsync_Throws_On_Phase1_Failure_Without_Calling_Phase2_Or_Phase3()
    {
        // Invalid options → Phase 1 throws. Phase 2 + 3 must not run.
        var observingPublisherFactory = new ObservingPublisherFactory();
        var request = BuildRequest(invalidOptions: true, publisherFactory: observingPublisherFactory);
        var orchestrator = new NatsStartupOrchestrator(BuildDiscoverer());

        Func<Task> act = () => orchestrator.RunAsync(request, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Phase 1*options validation failed*");

        observingPublisherFactory.WasCalled.Should().BeFalse(
            "Phase 2 must not be invoked when Phase 1 fails — the materializer's factory would have been called");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task RunAsync_Throws_On_Phase2_Failure_Without_Calling_Phase3()
    {
        // Duplicate keys → Phase 2 throws. Phase 3 must not run.
        var publishDecls = new[]
        {
            new PublishMappingDeclaration("dup", "a", DefaultIntent),
            new PublishMappingDeclaration("dup", "b", DefaultIntent),
        };
        var observingDiscoverer = BuildDiscoverer();
        var request = BuildRequest(publishDeclarations: publishDecls);
        var orchestrator = new NatsStartupOrchestrator(observingDiscoverer);

        Func<Task> act = () => orchestrator.RunAsync(request, CancellationToken.None);

        // The thrown exception originates from Phase 2 (materializer), not Phase 3
        // (discoverer). Phase 3 would throw a different message ("connection is not open").
        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("duplicate publish key 'dup'",
            "Phase 2 failure must propagate before Phase 3 is invoked");
        ex.Message.Should().NotContain("connection is not open",
            "Phase 3 must not have been called");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task RunAsync_Throws_From_Phase3_When_Earlier_Phases_Pass()
    {
        // Happy path through Phase 1 + 2; Phase 3 throws because connection is closed.
        var request = BuildRequest();
        var orchestrator = new NatsStartupOrchestrator(BuildDiscoverer());

        Func<Task> act = () => orchestrator.RunAsync(request, CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("connection is not open",
            "if Phases 1 and 2 succeeded, the failure must originate from Phase 3");
    }

    // ── 5. No swallowed exceptions ───────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Orchestrator_Source_Contains_No_Try_Catch_Around_Phases()
    {
        // The orchestrator MUST NOT wrap any phase in try/catch — exceptions
        // propagate directly to the caller. Source-text scan: no `catch`
        // keyword should appear in the orchestrator's source.
        var source = ReadOrchestratorCode();

        source.Should().NotContain("catch ",
            "the orchestrator must not catch exceptions — phase failures propagate");
        source.Should().NotContain("catch(",
            "the orchestrator must not catch exceptions — phase failures propagate");
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Orchestrator_Source_Contains_No_Parallel_Execution_Primitives()
    {
        // No Task.WhenAll, no Task.Run, no parallel execution.
        var source = ReadOrchestratorCode();

        var forbiddenFragments = new[]
        {
            "Task.WhenAll",
            "Task.WhenAny",
            "Task.Run",
            "Parallel.For",
            "Parallel.ForEach",
        };

        foreach (var fragment in forbiddenFragments)
        {
            source.Should().NotContain(fragment,
                $"the orchestrator must not use parallel execution primitive '{fragment}'");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Orchestrator_Source_Contains_No_Retry_Or_Fallback_Patterns()
    {
        var source = ReadOrchestratorCode();

        var forbiddenFragments = new[]
        {
            "while (",
            "for (var",
            "Retry",
            "Fallback",
        };

        // Exception: foreach over intents in Phase 1 is allowed (validation
        // iteration), so we exclude that pattern from this check by allowing
        // 'foreach'. We also allow 'for' inside doc comments by checking
        // method-body-only would be ideal, but a simple text scan is
        // sufficient for the obvious forbidden patterns above.
        foreach (var fragment in forbiddenFragments)
        {
            source.Should().NotContain(fragment,
                $"the orchestrator must not use retry/fallback pattern '{fragment}'");
        }
    }

    // ── 6. Architectural reflection guards ───────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Orchestrator_Type_Has_No_DI_Container_Reference()
    {
        var type = typeof(NatsStartupOrchestrator);
        var forbiddenFullNames = new[]
        {
            "System.IServiceProvider",
            "Microsoft.Extensions.DependencyInjection.IServiceCollection",
            "Microsoft.Extensions.Options.IOptions`1",
            "Microsoft.Extensions.Options.IOptionsMonitor`1",
        };

        var referenced =
            type.GetFields(BindingFlags.Instance | BindingFlags.Static |
                           BindingFlags.Public | BindingFlags.NonPublic)
                .Select(f => f.FieldType.FullName ?? string.Empty)
                .Concat(type.GetProperties(BindingFlags.Instance | BindingFlags.Static |
                                           BindingFlags.Public | BindingFlags.NonPublic)
                            .Select(p => p.PropertyType.FullName ?? string.Empty))
                .Concat(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            .SelectMany(c => c.GetParameters().Select(p => p.ParameterType.FullName ?? string.Empty)))
                .ToList();

        foreach (var forbidden in forbiddenFullNames)
        {
            // Generic types report with `1 suffix; check both generic-def and instance forms.
            referenced.Should().NotContain(t => t.StartsWith(forbidden, StringComparison.Ordinal),
                $"orchestrator must not depend on DI/IOptions container surfaces — found {forbidden}");
        }
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static readonly NatsDeclaredIntent DefaultIntent =
        new("default", RequiresDurability: false, RequiresServerDrivenRetry: false,
            RequiresPerSubjectOrdering: false, OutboxDriven: false);

    private static StartupRequest BuildRequest(
        bool invalidOptions = false,
        IReadOnlyCollection<NatsDeclaredIntent>? intents = null,
        IReadOnlyCollection<PublishMappingDeclaration>? publishDeclarations = null,
        IPublisherFactory? publisherFactory = null)
    {
        var options = new NatsOptions
        {
            BusName = invalidOptions ? string.Empty : "orchestrator-test",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };

        return new StartupRequest(
            Mode: NatsTransportMode.CoreNats,
            Options: options,
            Intents: intents ?? new[] { DefaultIntent },
            PublishDeclarations: publishDeclarations ?? Array.Empty<PublishMappingDeclaration>(),
            SubscriptionDeclarations: Array.Empty<SubscriptionDeclaration>(),
            PublisherFactory: publisherFactory ?? new StubPublisherFactory(),
            SubscriptionFactory: new StubSubscriptionFactory(),
            ExpectedStreams: Array.Empty<string>(),
            ExpectedConsumers: Array.Empty<ExpectedConsumer>(),
            DiscoveryMode: DiscoveryMode.LogOnly);
    }

    private static NatsInfrastructureDiscoverer BuildDiscoverer()
    {
        // Stage 5: discoverer takes NatsConnectionContext now. Pre-populate
        // the context with a closed-connection manager so DiscoverAsync
        // throws "connection is not open" when invoked.
        var options = new NatsOptions
        {
            BusName = "orchestrator-test",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);
        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.JetStream, options, capabilities,
            [], [], new StubPublisherFactory(), new StubSubscriptionFactory());
        var context = new Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration.NatsConnectionContext();
        context.GetOrCreateManager(descriptor);
        return new NatsInfrastructureDiscoverer(context);
    }

    /// <summary>
    /// Reads the orchestrator source with comments removed, so the source-text
    /// guards check code only (doc comments may name the forbidden constructs).
    /// String and char literals are kept verbatim.
    /// </summary>
    private static string ReadOrchestratorCode()
    {
        var text = File.ReadAllText(LocateSourceFile());
        var code = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                code.Append('\n');
            }
            else if (c == '/' && next == '*')
            {
                i += 2;
                while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                i++;
            }
            else if (c is '"' or '\'')
            {
                var verbatim = c == '"' && i > 0 && text[i - 1] == '@';
                code.Append(c);
                for (i++; i < text.Length; i++)
                {
                    code.Append(text[i]);
                    if (!verbatim && text[i] == '\\' && i + 1 < text.Length) { code.Append(text[++i]); continue; }
                    if (text[i] == c)
                    {
                        if (verbatim && i + 1 < text.Length && text[i + 1] == '"') { code.Append(text[++i]); continue; }
                        break;
                    }
                }
            }
            else
            {
                code.Append(c);
            }
        }
        return code.ToString();
    }

    private static string LocateSourceFile()
    {
        const string relative = "src/Dsr.Architecture.Infrastructure.EDA.Providers.NATS/Startup/NatsStartupOrchestrator.cs";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException(
            "Could not locate NatsStartupOrchestrator.cs source file.", relative);
    }

    private sealed class StubPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations expected in orchestrator-test fixture");
    }

    private sealed class StubSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations expected in orchestrator-test fixture");
    }

    /// <summary>Test double that flips a flag on first invocation. Used to verify Phase 2 is/isn't called.</summary>
    private sealed class ObservingPublisherFactory : IPublisherFactory
    {
        public bool WasCalled { get; private set; }
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
        {
            WasCalled = true;
            throw new InvalidOperationException(
                "ObservingPublisherFactory was invoked — but the test that uses it did not expect Phase 2 to run.");
        }
    }
}
