using Dsr.Qgs.Core;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

// FS-QGS-RATCHET criterion e: the sidecar stays schemaVersion 1 and the committed v1 file keeps loading.
public class BaselineMetaIoTests : IDisposable
{
    // Byte-exact copy of the sidecar committed on main (git show main:.qgs/baseline.meta.json; no trailing newline).
    // A copy on purpose: CI rewrites .qgs/baseline.meta.json after merge and v1 coverage would be lost.
    private const string CommittedV1Meta = """
        {
          "schemaVersion": 1,
          "commitSha": "28eaf6e344f907e9cc1e678ad90c76fcdafe6d10",
          "lastUpdated": "2026-12-01T01:56:46Z",
          "lastScore": 36.52,
          "lastHigh": 42,
          "lastMedium": 91,
          "lastLow": 115,
          "lastNone": 111,
          "lastGenuineFailures": 48
        }
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("qgs-meta-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void WriteMeta(string json) => File.WriteAllText(BaselineMetaIo.PathFor(_dir), json);

    private static BaselineMeta Sample(double? like, int? entering, int? leaving) =>
        new(1, "abc", new DateTimeOffset(2026, 12, 1, 1, 56, 46, TimeSpan.Zero), 34.82, 48, 115, 76, 172, 48,
            like, entering, leaving);

    [Fact]
    public async Task Load_ShouldReadTheCommittedV1Sidecar_WithNewFieldsNull()
    {
        WriteMeta(CommittedV1Meta);

        var meta = await BaselineMetaIo.LoadAsync(_dir, CancellationToken.None);

        meta.Should().NotBeNull();
        meta!.SchemaVersion.Should().Be(1);
        meta.CommitSha.Should().Be("28eaf6e344f907e9cc1e678ad90c76fcdafe6d10");
        meta.LastUpdated.Should().Be(new DateTimeOffset(2026, 12, 1, 1, 56, 46, TimeSpan.Zero));
        meta.LastScore.Should().Be(36.52);
        (meta.LastHigh, meta.LastMedium, meta.LastLow, meta.LastNone).Should().Be((42, 91, 115, 111));
        meta.LastGenuineFailures.Should().Be(48);
        meta.LikeForLikeScore.Should().BeNull();
        meta.EnteringCount.Should().BeNull();
        meta.LeavingCount.Should().BeNull();
    }

    [Fact]
    public async Task SaveThenLoad_ShouldKeepLikeForLikeScoreAndCounts()
    {
        await BaselineMetaIo.SaveAsync(_dir, Sample(38.94, 52, 0), CancellationToken.None);

        var meta = await BaselineMetaIo.LoadAsync(_dir, CancellationToken.None);

        meta!.LikeForLikeScore.Should().Be(38.94);
        meta.EnteringCount.Should().Be(52);
        meta.LeavingCount.Should().Be(0);
        meta.LastScore.Should().Be(34.82);
        meta.SchemaVersion.Should().Be(1);
    }

    [Fact]
    public async Task SaveThenLoad_ShouldKeepNulls_WhenNoPriorBaselineExisted()
    {
        await BaselineMetaIo.SaveAsync(_dir, Sample(null, null, null), CancellationToken.None);

        var meta = await BaselineMetaIo.LoadAsync(_dir, CancellationToken.None);

        meta!.LikeForLikeScore.Should().BeNull();
        meta.EnteringCount.Should().BeNull();
        meta.LeavingCount.Should().BeNull();
    }

    [Fact]
    public async Task Load_ShouldReadExplicitJsonNullsAsNull()
    {
        WriteMeta(CommittedV1Meta.Replace(
            "\"lastGenuineFailures\": 48",
            "\"lastGenuineFailures\": 48,\n  \"likeForLikeScore\": null,\n  \"enteringCount\": null,\n  \"leavingCount\": null"));

        var meta = await BaselineMetaIo.LoadAsync(_dir, CancellationToken.None);

        meta!.LikeForLikeScore.Should().BeNull();
        meta.EnteringCount.Should().BeNull();
        meta.LeavingCount.Should().BeNull();
        meta.LastGenuineFailures.Should().Be(48);
    }

    [Fact]
    public async Task Load_ShouldThrow_WhenSchemaVersionIsUnknown()
    {
        WriteMeta(CommittedV1Meta.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"));

        var act = () => BaselineMetaIo.LoadAsync(_dir, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*schemaVersion=2*");
    }

    [Fact]
    public async Task Load_ShouldReturnNull_WhenNoSidecarExists()
    {
        (await BaselineMetaIo.LoadAsync(_dir, CancellationToken.None)).Should().BeNull();
    }
}
