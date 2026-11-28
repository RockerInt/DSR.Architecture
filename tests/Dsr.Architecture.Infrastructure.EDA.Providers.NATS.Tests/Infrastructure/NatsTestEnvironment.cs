using DotNet.Testcontainers.Configurations;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;

/// <summary>
/// Outcome of the pre-start environment check for a Testcontainers-backed NATS test.
/// </summary>
internal enum NatsTestEnvironmentDecision
{
    /// <summary>Start the container. Any failure from here on is a test failure.</summary>
    Start,

    /// <summary>Local run without Docker: skip with <see cref="NatsTestEnvironment.LocalSkipReason"/>.</summary>
    SkipLocally,

    /// <summary>CI run without Docker: this must fail, never skip.</summary>
    FailDockerMissingInCi,
}

/// <summary>
/// Test-only gate for the NATS integration classes. It decides, before
/// <c>StartAsync</c>, whether a run should start the container, skip (local
/// only) or fail (CI). It only reads the <c>CI</c> environment variable and
/// holds no state.
/// </summary>
internal static class NatsTestEnvironment
{
    /// <summary>Upper bound for the daemon ping.</summary>
    public static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Name of the environment variable that marks a CI run.</summary>
    public const string CiVariableName = "CI";

    /// <summary>Tracking id of the backlog item that governs the local skip path.</summary>
    public const string TrackingId = "TESTING-ENV-001";

    /// <summary>Skip reason used for local runs without Docker. Carries <see cref="TrackingId"/>.</summary>
    public const string LocalSkipReason =
        "Docker is not available locally; NATS integration test skipped (" + TrackingId + "). CI never skips.";

    /// <summary>Failure message used when CI has no Docker.</summary>
    public const string CiMissingDockerMessage =
        "Docker is not available in CI; NATS integration tests must run, not skip (" + TrackingId + ").";

    /// <summary>True when the <c>CI</c> variable is set to a non-empty value.</summary>
    public static bool IsCi()
        => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(CiVariableName));

    /// <summary>
    /// Reports whether a Docker daemon is reachable: an endpoint must resolve
    /// and the daemon must answer a ping within <see cref="PingTimeout"/>.
    /// Absence is reported as <c>false</c> together with the caught exception (null when no endpoint resolved). Only the specific exception types
    /// that signal an absent or unreachable daemon are caught (asserted by
    /// type); any other exception propagates.
    /// </summary>
    public static async Task<(bool IsAvailable, Exception? Failure)> ProbeDockerAsync()
    {
        try
        {
            var auth = TestcontainersSettings.OS.DockerEndpointAuthConfig;
            if (auth is null)
            {
                return (false, null);
            }

            using var timeout = new CancellationTokenSource(PingTimeout);
            using var configuration = auth.GetDockerClientConfiguration(Guid.Empty);
            using var client = configuration.CreateClient();
            await client.System.PingAsync(timeout.Token).ConfigureAwait(false);
            return (true, null);
        }
        catch (ArgumentException ex)
        {
            // Testcontainers: no Docker endpoint could be resolved.
            return (false, ex);
        }
        catch (HttpRequestException ex)
        {
            return (false, ex);
        }
        catch (OperationCanceledException ex)
        {
            return (false, ex);
        }
        catch (System.IO.IOException ex)
        {
            return (false, ex);
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            return (false, ex);
        }
        catch (Docker.DotNet.DockerApiException ex)
        {
            return (false, ex);
        }
    }

    /// <summary>Decides what to do for the current process, before <c>StartAsync</c>.</summary>
    public static async Task<(NatsTestEnvironmentDecision Decision, Exception? DockerFailure)> DecideAsync()
    {
        var (isAvailable, failure) = await ProbeDockerAsync().ConfigureAwait(false);
        return (Decide(IsCi(), isAvailable), failure);
    }

    /// <summary>
    /// Pure CI failure text: <see cref="CiMissingDockerMessage"/> plus the
    /// probe's exception type and message, or a fixed cause when no exception
    /// was caught.
    /// </summary>
    public static string BuildCiMissingDockerMessage(Exception? dockerFailure)
    {
        var cause = dockerFailure is null
            ? "no Docker endpoint could be resolved"
            : dockerFailure.GetType().FullName + ": " + dockerFailure.Message;
        return CiMissingDockerMessage + " Cause: " + cause;
    }

    /// <summary>Pure decision table, kept separate so it can be unit tested.</summary>
    public static NatsTestEnvironmentDecision Decide(bool isCi, bool isDockerAvailable)
    {
        if (isDockerAvailable)
        {
            return NatsTestEnvironmentDecision.Start;
        }

        return isCi
            ? NatsTestEnvironmentDecision.FailDockerMissingInCi
            : NatsTestEnvironmentDecision.SkipLocally;
    }
}
