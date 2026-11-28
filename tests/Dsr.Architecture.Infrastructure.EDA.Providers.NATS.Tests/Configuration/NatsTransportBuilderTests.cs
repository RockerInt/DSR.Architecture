using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Dsr.Architecture.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Configuration;

/// <summary>
/// Unit tests for <see cref="NatsTransportBuilder"/> + <see cref="NatsEdaBuilderExtensions"/>.
/// Step-24 invariants:
/// <list type="number">
///   <item><description>No internal types exposed in the public API.</description></item>
///   <item><description>DI container resolves required services.</description></item>
///   <item><description>Multiple registrations are deterministic (idempotent via <c>TryAdd*</c>).</description></item>
///   <item><description>Options are correctly bound.</description></item>
///   <item><description>Orchestrator is the only public startup entry point.</description></item>
///   <item><description>Mode selection is registration-time only (no runtime branching).</description></item>
/// </list>
/// </summary>
public sealed class NatsTransportBuilderTests
{
    // ── 1. Public surface contains no internal-leaking types ─────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Public_Surface_Of_Builder_Does_Not_Leak_Forbidden_Internal_Types()
    {
        // The NatsTransportBuilder is public. Its surface (properties +
        // public methods) must not expose any of the forbidden internal
        // architecture types named in Step 24's HARD list.
        var builderType = typeof(NatsTransportBuilder);
        var forbiddenTypeNames = new[]
        {
            "NatsConnectionDescriptor",
            "NatsTransportBindings",
            "NatsCapabilitySet",
            "NatsSubjectRuleSet",
            "NatsConnectionManager",
            "NatsInfrastructureDiscoverer",
            "NatsStartupOrchestrator",
            "NatsBindingMaterializer",
            "NatsCapabilityResolver",
            "NatsCapabilityValidator",
            "NatsOptionsValidator",
        };

        var leaks = new List<string>();

        foreach (var prop in builderType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (forbiddenTypeNames.Contains(prop.PropertyType.Name))
            {
                leaks.Add($"property {prop.Name} : {prop.PropertyType.Name}");
            }
        }

        foreach (var method in builderType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            if (forbiddenTypeNames.Contains(method.ReturnType.Name))
            {
                leaks.Add($"method {method.Name} returns {method.ReturnType.Name}");
            }
            foreach (var param in method.GetParameters())
            {
                if (forbiddenTypeNames.Contains(param.ParameterType.Name))
                {
                    leaks.Add($"method {method.Name} param {param.Name} : {param.ParameterType.Name}");
                }
            }
        }

        leaks.Should().BeEmpty(
            "NatsTransportBuilder must not expose any forbidden internal type. Leaks: " + string.Join("; ", leaks));
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Only_Two_Public_Types_Exposed_From_Configuration_Namespace()
    {
        // Step 24's contribution to the public surface is precisely
        // NatsTransportBuilder + NatsEdaBuilderExtensions. Any other
        // public type appearing in the Configuration/ namespace is a
        // leak.
        var assembly = typeof(NatsTransportBuilder).Assembly;
        var publicTypesInConfigNs = assembly.GetExportedTypes()
            .Where(t => t.Namespace == "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration")
            .Where(t => t != typeof(NatsTransportBuilder)
                     && t != typeof(NatsEdaBuilderExtensions)
                     && t != typeof(NatsOptions)            // pre-existing public; configuration surface
                     && t.Name != "NatsJetStreamOptions"    // sub-options of NatsOptions (pre-existing public)
                     && t.Name != "NatsDeadLetterOptions"
                     && t.Name != "NatsSubjectOptions"
                     && t.Name != "NatsSecurity"
                     && t.Name != "NatsTlsMode"
                     && t.Name != "NatsCredentialsMode"
                     // Approved public surface of the NATS provider (maintainer sign-off,
                     // PR #5): enum types of the public NatsJetStreamOptions.AssertMode and
                     // NatsDeadLetterOptions.NamingMode properties.
                     && t.Name != "JetStreamAssertMode"
                     && t.Name != "DeadLetterNamingMode")
            .Select(t => t.Name)
            .ToList();

        publicTypesInConfigNs.Should().BeEmpty(
            "only the builder + extensions + pre-existing options surface should be public. Unexpected: " + string.Join(", ", publicTypesInConfigNs));
    }

    // ── 2. DI registrations resolve correctly ────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Build_Surfaces_Validator_Reason_When_Options_Are_Invalid()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services, b =>
        {
            b.Options.Servers = "nats://broker:4222";   // non-loopback with TlsMode = None
        }, busName: "orders");

        var monitor = sp.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<NatsOptions>>();
        Action act = () => monitor.Get("orders");

        act.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>()
            .WithMessage("*NATS options invalid*TlsMode = None is only permitted against loopback servers*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Build_Registers_NatsOptions_With_Bus_Named_Binding()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services, b =>
        {
            // Loopback, distinct from the helper default (localhost): TlsMode = None is
            // only valid against loopback servers (NatsOptionsValidator).
            b.Options.Servers = "nats://127.0.0.1:4222";
            b.Options.ConnectionTimeout = TimeSpan.FromSeconds(7);
            b.Options.ReconnectWait = TimeSpan.FromSeconds(2);
            b.Options.MaxReconnects = 5;
            b.Options.RequestTimeout = TimeSpan.FromSeconds(10);
        }, busName: "orders");

        var monitor = sp.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<NatsOptions>>();
        var bound = monitor.Get("orders");

        bound.Servers.Should().Be("nats://127.0.0.1:4222");
        bound.BusName.Should().Be("orders");
        bound.ConnectionTimeout.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Build_Registers_NatsStartupOrchestrator_As_Single_Entry_Point()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services);

        // Resolving the orchestrator must succeed — it is the public
        // single entry point for provider startup.
        var orchestrator = sp.GetService<NatsStartupOrchestrator>();
        orchestrator.Should().NotBeNull(
            "the orchestrator is the single startup entry point; it must be DI-resolvable");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Build_Registers_Discoverer_For_Use_By_Orchestrator()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services);

        sp.GetService<NatsInfrastructureDiscoverer>().Should().NotBeNull(
            "the discoverer is required by the orchestrator's Phase 3");
    }

    // ── 3. Mode selection is registration-time ───────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Default_Mode_Is_CoreNats()
    {
        var builder = new NatsTransportBuilder();
        builder.Mode.Should().Be(NatsTransportMode.CoreNats);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UseJetStream_Captures_JetStream_Mode()
    {
        var builder = new NatsTransportBuilder();
        var fluent = builder.UseJetStream();

        fluent.Should().BeSameAs(builder, "UseJetStream returns the same builder for fluent chaining");
        builder.Mode.Should().Be(NatsTransportMode.JetStream);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UseCoreNats_Captures_CoreNats_Mode()
    {
        var builder = new NatsTransportBuilder().UseJetStream().UseCoreNats();
        builder.Mode.Should().Be(NatsTransportMode.CoreNats);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Build_With_CoreNats_Registers_NatsCorePublisherFactory()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services, b => b.UseCoreNats());

        var factory = sp.GetRequiredService<IPublisherFactory>();
        factory.GetType().Name.Should().Be("NatsCorePublisherFactoryImpl");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Build_With_JetStream_Registers_JetStreamPublisherFactory()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services, b => b.UseJetStream());

        var factory = sp.GetRequiredService<IPublisherFactory>();
        factory.GetType().Name.Should().Be("JetStreamPublisherFactoryImpl");
    }

    // ── 4. Idempotent registration via TryAdd* ───────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Multiple_Builds_On_Same_Service_Collection_Do_Not_Duplicate_Singletons()
    {
        var services = new ServiceCollection();
        var (sp, _) = BuildAndCompose(services);

        // Second Build (simulating a misuse / double-registration). Because
        // the registrations use TryAdd*, the singleton remains a single
        // instance.
        var builder2 = new NatsTransportBuilder();
        builder2.Options.Servers = "nats://other:4222";
        var fakeBuilder = new TestEdaBuilder("orders", services);
        ((EdaTransportBuilder)builder2).GetType()
            .GetMethod("Build", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(builder2, new object[] { fakeBuilder });

        var sp2 = services.BuildServiceProvider();
        var orchestrators = sp2.GetServices<NatsStartupOrchestrator>().ToList();
        orchestrators.Should().HaveCount(1,
            "TryAddSingleton must keep the orchestrator a single instance across repeated Build calls");
    }

    // ── 5. Architectural reflection ──────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Builder_Inherits_From_EdaTransportBuilder()
    {
        typeof(EdaTransportBuilder).IsAssignableFrom(typeof(NatsTransportBuilder)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void ProviderName_Is_Stable_String()
    {
        new NatsTransportBuilder().ProviderName.Should().Be("nats");
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Builder_Type_Is_Sealed()
    {
        typeof(NatsTransportBuilder).IsSealed.Should().BeTrue(
            "the builder is sealed to prevent inheritance-based extension that could leak internals");
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Public_Surface_Mode_Selection_Has_No_Boolean_Parameters()
    {
        // Step 24 spec: no boolean parameters in public methods. Mode is
        // selected via two named methods.
        var publicMethods = typeof(NatsTransportBuilder)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);

        foreach (var method in publicMethods)
        {
            foreach (var param in method.GetParameters())
            {
                param.ParameterType.Should().NotBe(typeof(bool),
                    $"public method {method.Name} parameter {param.Name} is bool — not allowed per Step 24");
            }
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void AddNats_Extension_Is_Public_And_Returns_IEdaBuilder()
    {
        var method = typeof(NatsEdaBuilderExtensions).GetMethod(
            nameof(NatsEdaBuilderExtensions.AddNats),
            BindingFlags.Public | BindingFlags.Static);

        method.Should().NotBeNull();
        method!.ReturnType.Should().Be(typeof(IEdaBuilder));
    }

    // ── 6. Build does not perform startup work ───────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Build_Does_Not_Open_Connections_Or_Materialize_Bindings()
    {
        // Source-text scan: the Build method must not invoke any startup-phase
        // functions directly. Materialization, capability resolution, and
        // connection construction are deferred to runtime.
        var sourcePath = LocateSourceFile();
        var source = File.ReadAllText(sourcePath);

        var forbiddenFragments = new[]
        {
            ".Materialize(",      // NatsBindingMaterializer.Materialize
            ".ConnectAsync(",     // NatsConnectionManager.ConnectAsync
            ".RunAsync(",         // NatsStartupOrchestrator.RunAsync
            ".DiscoverAsync(",    // NatsInfrastructureDiscoverer.DiscoverAsync
        };

        foreach (var fragment in forbiddenFragments)
        {
            source.Should().NotContain(fragment,
                $"the builder must not execute startup phases — '{fragment}' is forbidden in registration code");
        }
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static (IServiceProvider Sp, NatsTransportBuilder Builder) BuildAndCompose(
        ServiceCollection services,
        Action<NatsTransportBuilder>? configure = null,
        string busName = "test-bus")
    {
        var builder = new NatsTransportBuilder();
        builder.Options.Servers = "nats://localhost:4222";
        builder.Options.ConnectionTimeout = TimeSpan.FromSeconds(5);
        builder.Options.ReconnectWait = TimeSpan.FromSeconds(1);
        builder.Options.MaxReconnects = -1;
        builder.Options.RequestTimeout = TimeSpan.FromSeconds(10);
        configure?.Invoke(builder);

        var fakeBuilder = new TestEdaBuilder(busName, services);
        // Invoke the protected Build via reflection — the framework calls
        // it for us when AddTransport runs; in tests we drive it directly.
        typeof(EdaTransportBuilder)
            .GetMethod("Build", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(builder, new object[] { fakeBuilder });

        // Stub a ConsumerDelegate + IConsumerDispositionResolver since the
        // subscription factories require them in DI.
        services.AddSingleton<ConsumerDelegate>(
            (envelope, ctx, ct) => Task.FromResult(Outcome.Success()));
        services.AddSingleton<IConsumerDispositionResolver>(new StubDispositionResolver());
        services.AddLogging();

        return (services.BuildServiceProvider(), builder);
    }

    private static string LocateSourceFile()
    {
        const string relative = "src/Dsr.Architecture.Infrastructure.EDA.Providers.NATS/Configuration/NatsTransportBuilder.cs";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate NatsTransportBuilder.cs", relative);
    }

    private sealed class TestEdaBuilder : IEdaBuilder
    {
        public TestEdaBuilder(string busName, IServiceCollection services)
        {
            BusName = busName;
            Services = services;
        }
        public string BusName { get; }
        public IServiceCollection Services { get; }
        public IEdaBuilder UseSerializer<TSerializer>() where TSerializer : class, Abstractions.Serialization.IEventSerializer => this;
        public IEdaBuilder UseTopicResolver<TResolver>() where TResolver : class, Abstractions.Routing.ITopicResolver => this;
        public IEdaBuilder MapEvent<TEvent>(Action<EventMappingBuilder<TEvent>>? configure = null) where TEvent : Abstractions.Contracts.IIntegrationEvent => this;
        public IEdaBuilder ConfigureConsumerPipeline(Action<EdaConsumerPipelineOptions> configure) => this;
        public IEdaBuilder AddTransport<TTransport>(Action<TTransport> configure) where TTransport : EdaTransportBuilder, new() => this;
        public IEdaBuilder AddOutbox<TOutboxStore>() where TOutboxStore : class, Abstractions.Outbox.IOutboxStore => this;
        public IEdaBuilder AddInbox<TInboxStore>() where TInboxStore : class, Abstractions.Inbox.IInboxStore => this;
        public IEdaBuilder MapConsumer<TEvent, TConsumer>(Action<ConsumerMappingBuilder>? configure = null)
            where TEvent : Abstractions.Contracts.IIntegrationEvent
            where TConsumer : class, IEventConsumer<TEvent>
            => this;
    }

    private sealed class StubDispositionResolver : IConsumerDispositionResolver
    {
        public ConsumerDisposition Resolve(Abstractions.Contracts.EventEnvelope envelope, Outcome outcome)
            => ConsumerDisposition.Ack;
    }
}
