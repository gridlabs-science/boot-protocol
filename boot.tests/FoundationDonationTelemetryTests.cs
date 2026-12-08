using System.Text.Json;
using boot_portal.Models;
using boot_portal.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace boot.tests;

[TestClass]
public sealed class FoundationDonationTelemetryTests
{
    private const string Foundation = FoundationDonationTelemetry.Address;
    private const string Other = "bc1qvxy2y2z5sg3h3wyp8lddmd96r00mvt3c5yrjmv";
    private static readonly DateTimeOffset SampleTime = new(2026, 12, 8, 16, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void AnonymousAndOptInWorkAreCountedOnceAndFeeWorkDoesNotCountAgainstRate()
    {
        var clock = new FakeClock(SampleTime.AddHours(-1));
        var tracker = new FoundationDonationTelemetry(new PoolConfig { EnableFoundationDonationFeed = true }, clock);
        clock.Now = SampleTime;
        var batch = Batch(Entry("private-channel-one", Foundation + ".secret-worker", 80, 20, 120),
            Entry("private-channel-two", Foundation + ".donate-Alice", 140, 40, 500),
            Entry("private-channel-three", Foundation + ".donate-alice", 100, 0, 350),
            Entry("private-channel-four", Other + ".donate-Bob", 1000, 0, 10_000, Other),
            Entry("private-channel-five", Foundation, 40, 0, 90));
        tracker.Observe(batch, "sv2");
        tracker.Observe(batch, "sv2");
        var data = tracker.Read();
        Assert.AreEqual(4L, data.AcceptedShares24h);
        Assert.AreEqual(500d, data.BestSubmittedDifficulty24h);
        Assert.AreEqual(300d * 4_294_967_296 / 300, data.Hashrate5mHs);
        Assert.AreEqual(300d * 4_294_967_296 / 3600, data.Hashrate1hHs);
        Assert.AreEqual(1, data.ActivePublicDonors1h);
        Assert.AreEqual("alice", data.Donors.Single().Alias);
        Assert.AreEqual(2L, data.Donors.Single().AcceptedShares24h);
        string exported = JsonSerializer.Serialize(data);
        Assert.IsFalse(exported.Contains("private-channel", StringComparison.Ordinal));
        Assert.IsFalse(exported.Contains("secret-worker", StringComparison.Ordinal));
        Assert.IsFalse(exported.Contains("donate-Bob", StringComparison.Ordinal));
    }

    [TestMethod]
    public void FeedIsOptInMainnetAndDoesNotInventRatesFromMissingCoverage()
    {
        var clock = new FakeClock(SampleTime);
        var config = new PoolConfig();
        var tracker = new FoundationDonationTelemetry(config, clock);
        var batch = Batch(Entry("test", Foundation + ".donate-@invalid", 100, 0, 700));
        tracker.Observe(batch, "sv2");
        Assert.IsFalse(tracker.Enabled);
        config.EnableFoundationDonationFeed = true;
        config.BitcoinNetwork = "testnet4";
        Assert.IsFalse(tracker.Enabled);
        config.BitcoinNetwork = "mainnet";
        batch.ChannelScopeVersion = 0;
        tracker.Observe(batch, "sv2");
        Assert.IsNull(tracker.Read().LastAdapterBatchUtc);
        batch.ChannelScopeVersion = 2;
        tracker.Observe(batch, "datum");
        Assert.IsNull(tracker.Read().LastAdapterBatchUtc);
        tracker.Observe(batch, "sv2");
        Assert.AreEqual(1L, tracker.Read().AcceptedShares24h);
        Assert.AreEqual(0, tracker.Read().Donors.Length);
        Assert.IsNull(tracker.Read().Hashrate5mHs);
        Assert.IsTrue(tracker.Read().PartialCoverage);
        clock.Now = SampleTime.AddMinutes(8);
        Assert.IsTrue(tracker.Read().Stale);
        Assert.IsNull(tracker.Read().Hashrate1hHs);
        clock.Now = SampleTime.AddHours(24);
        tracker.Observe(batch, "sv2");
        Assert.AreEqual(0L, tracker.Read().AcceptedShares24h);
    }

    private static LocalMiningTelemetryBatchDto Batch(params LocalMiningTelemetryEntryDto[] entries) =>
        new() { SourceInstance = "gridpool-sv2-pool", ChannelScopeVersion = 2, Entries = [.. entries] };

    private static LocalMiningTelemetryEntryDto Entry(string channel, string username, double work,
        double fee, double best, string address = Foundation) => new()
    {
        ChannelId = channel, PayoutAddress = address, Username = username,
        WindowStartUtc = SampleTime.UtcDateTime.AddSeconds(-10),
        WindowEndUtc = SampleTime.UtcDateTime.AddSeconds(-5),
        AcceptedShareCount = 1, AcceptedWorkDifficulty = work, FeeWorkDifficulty = fee, BestDifficulty = best
    };

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
