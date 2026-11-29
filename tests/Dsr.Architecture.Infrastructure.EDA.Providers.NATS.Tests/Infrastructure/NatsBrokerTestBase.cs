using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using NATS.Client.Core;
using NATS.Client.JetStream;
using Testcontainers.Nats;
using Xunit;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;

/// <summary>
/// Starts one Testcontainers NATS broker (JetStream explicitly enabled) per
/// test. The skip/fail decision is taken by <see cref="NatsTestEnvironment"/>
/// before <c>StartAsync</c>: under CI a missing Docker daemon or a failed
/// start fails the test; locally a missing daemon skips with the
/// <c>TESTING-ENV-001</c> reason. No exception is swallowed. Under CI the
/// failure carries the Docker probe's exception as <c>InnerException</c> and
/// in its message.
/// </summary>
/// <remarks>
/// Justifications (K.3, copy into the PR description):
/// <list type="bullet">
/// <item>CS0060/HC4: this type is <c>public</c> because the end-to-end test
/// classes that derive from it are public xUnit classes (xUnit1000), and a
/// public class cannot derive from a less accessible base (CS0060). It is not
/// package surface: the test project is not packed.</item>
/// <item>Option D / K.3.3: the tests that use this base construct
/// <c>JetStreamSubscriptionHost</c>, <c>NatsConnectionManager</c> and
/// <c>NatsInfrastructureDiscoverer</c> with <c>new</c>, because the approved
/// Option D (Macro Plan v4 section 5) drives settlement through the internal
/// per-message entry point <c>ProcessMessageAsync</c>, reached via
/// InternalsVisibleTo. DI composition would bring in the host runner and its
/// <c>Task.Run</c> loop, which Option D deliberately excludes
/// (<c>UNIFICATION-003</c>). There is no reflection and no private state.</item>
/// <item>FF-T01: the declaration below must stay on one line with
/// <c>: IAsyncLifetime</c> on it. The fitness test exempts a public type whose
/// declaration line matches <c>IAsyncLifetime</c>. Note that this exemption is
/// worded for <c>IClassFixture</c> fixtures; this type passes on the mechanism
/// (declaration-line regex), and is public for the CS0060 reason above.</item>
/// </list>
/// </remarks>
public abstract class NatsBrokerTestBase : IAsyncLifetime
{
    private readonly NatsContainer _container = new NatsBuilder().WithImage(NatsTestImage.Reference).WithCommand("--jetstream").Build();
    private NatsTestEnvironmentDecision _decision;

    public async Task InitializeAsync()
    {
        var (decision, dockerFailure) = await NatsTestEnvironment.DecideAsync();
        _decision = decision;
        if (_decision == NatsTestEnvironmentDecision.FailDockerMissingInCi)
        {
            throw new InvalidOperationException(
                NatsTestEnvironment.BuildCiMissingDockerMessage(dockerFailure), dockerFailure);
        }

        if (_decision == NatsTestEnvironmentDecision.Start)
        {
            try
            {
                await _container.StartAsync();
            }
            catch
            {
                await _container.DisposeAsync();
                throw;
            }
        }
    }

    public async Task DisposeAsync()
    {
        if (_decision == NatsTestEnvironmentDecision.Start)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>Xunit skip must be raised from the test body, so tests call this first.</summary>
    protected void SkipIfDockerUnavailable()
        => Skip.If(_decision == NatsTestEnvironmentDecision.SkipLocally, NatsTestEnvironment.LocalSkipReason);

    protected NatsOpts BuildOpts() => NatsOpts.Default with { Url = _container.GetConnectionString() };

    protected NatsOptions BuildOptions() => new()
    {
        BusName = "e2e-bus",
        Servers = _container.GetConnectionString(),
        ConnectionTimeout = TimeSpan.FromSeconds(5),
        ReconnectWait = TimeSpan.FromMilliseconds(250),
        MaxReconnects = 3,
        RequestTimeout = TimeSpan.FromSeconds(5),
    };

    /// <summary>Proves the broker really runs JetStream (the call fails when it is disabled).</summary>
    protected static async Task AssertJetStreamEnabledAsync(NatsJSContext js, CancellationToken cancellationToken)
    {
        var account = await js.GetAccountInfoAsync(cancellationToken);
        account.Should().NotBeNull("the broker must report JetStream account info");
    }
}
