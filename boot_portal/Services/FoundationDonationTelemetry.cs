using System.Text.RegularExpressions;
using boot_portal.Models;
using boot_portal.Utils;

namespace boot_portal.Services;

public sealed class FoundationDonationTelemetry(PoolConfig config, TimeProvider clock)
{
    public const string Address = "bc1qce93hy5rhg02s6aeu7mfdvxg76x66pqqtrvzs3";
    public const string Website = "https://gridpool.net";
    private const int MaxAliases = 64;
    private const int MaxRecentEntries = 20_000;
    private const double HashesPerDifficulty = 4_294_967_296d;
    private static readonly Regex PublicAlias = new(@"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,23}\z", RegexOptions.CultureInvariant);
    private readonly object _sync = new();
    private readonly DateTimeOffset _started = clock.GetUtcNow();
    private readonly Dictionary<(long Minute, string Alias), Totals> _buckets = [];
    private readonly Dictionary<(string Channel, DateTime Start, DateTime End), DateTimeOffset> _recent = [];
    private DateTimeOffset? _lastBatch;
    private DateTimeOffset? _lastDonation;
    private DateTimeOffset? _lastOverflow;

    public bool Enabled => config.EnableFoundationDonationFeed && config.BitcoinNetwork == BitcoinScript.Mainnet;

    public void Observe(LocalMiningTelemetryBatchDto batch, string source)
    {
        if (!Enabled || source != "sv2" || batch.SourceInstance != "gridpool-sv2-pool" ||
            batch.ChannelScopeVersion != 2 || batch.Entries.Count == 0)
            return;

        DateTimeOffset now = clock.GetUtcNow();
        lock (_sync)
        {
            Trim(now);
            _lastBatch = now;
            var aliases = _buckets.Keys.Select(key => key.Alias).Where(alias => alias.Length > 0).ToHashSet();
            foreach (var entry in batch.Entries)
            {
                if (!string.Equals(entry.PayoutAddress.Trim(), Address, StringComparison.OrdinalIgnoreCase) ||
                    entry.AcceptedShareCount is <= 0 or > 1_000_000 || !double.IsFinite(entry.AcceptedWorkDifficulty) ||
                    entry.AcceptedWorkDifficulty is < 0 or > 1e30 || !double.IsFinite(entry.FeeWorkDifficulty) ||
                    entry.FeeWorkDifficulty < 0 || !double.IsFinite(entry.BestDifficulty) || entry.BestDifficulty < 0 ||
                    entry.WindowEndUtc < now.UtcDateTime.AddMinutes(-2) ||
                    entry.WindowEndUtc > now.UtcDateTime.AddSeconds(15) ||
                    entry.WindowStartUtc > entry.WindowEndUtc || entry.WindowEndUtc - entry.WindowStartUtc > TimeSpan.FromMinutes(2) ||
                    entry.ChannelId is not { Length: > 0 and <= 32 })
                    continue;

                var key = (entry.ChannelId, entry.WindowStartUtc, entry.WindowEndUtc);
                if (_recent.ContainsKey(key))
                    continue;
                if (_recent.Count >= MaxRecentEntries)
                {
                    _lastOverflow = now;
                    continue;
                }
                _recent.Add(key, now);

                string alias = ReadAlias(entry.Username);
                if (alias.Length > 0 && !aliases.Contains(alias))
                {
                    if (aliases.Count >= MaxAliases)
                    {
                        _lastOverflow = now;
                        alias = string.Empty;
                    }
                    else
                        aliases.Add(alias);
                }
                double work = Math.Max(0, entry.AcceptedWorkDifficulty - entry.FeeWorkDifficulty);
                long minute = Math.Min(now.ToUnixTimeSeconds(), new DateTimeOffset(entry.WindowEndUtc).ToUnixTimeSeconds()) / 60;
                var bucket = (minute, alias);
                _buckets[bucket] = _buckets.GetValueOrDefault(bucket).Add(new(work, entry.AcceptedShareCount, entry.BestDifficulty));
                _lastDonation = now;
            }
        }
    }

    public FoundationDonationSnapshot Read()
    {
        DateTimeOffset now = clock.GetUtcNow();
        lock (_sync)
        {
            Trim(now);
            long minute = now.ToUnixTimeSeconds() / 60;
            bool stale = _lastBatch is null || now - _lastBatch > TimeSpan.FromMinutes(2);
            var five = new Totals();
            var hour = new Totals();
            var day = new Totals();
            var donors = new Dictionary<string, (Totals Totals, Totals Hour)>();
            foreach (var (key, value) in _buckets)
            {
                bool lastHour = key.Minute >= minute - 60 && key.Minute < minute;
                if (key.Minute >= minute - 5 && key.Minute < minute) five = five.Add(value);
                if (lastHour) hour = hour.Add(value);
                day = day.Add(value);
                if (key.Alias.Length == 0) continue;
                var donor = donors.GetValueOrDefault(key.Alias);
                donors[key.Alias] = (donor.Totals.Add(value), lastHour ? donor.Hour.Add(value) : donor.Hour);
            }

            return new(now, _started, _lastBatch, _lastDonation, stale,
                now - _started < TimeSpan.FromHours(24) || _lastOverflow is not null || stale,
                Rate(five, 5), Rate(hour, 60), day.Shares, day.Shares > 0 ? day.Best : null,
                donors.Count(pair => pair.Value.Hour.Shares > 0),
                donors.OrderByDescending(pair => pair.Value.Totals.Best).ThenBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new FoundationDonor(pair.Key, Rate(pair.Value.Hour, 60),
                        pair.Value.Totals.Shares, pair.Value.Totals.Best)).ToArray());

            double? Rate(Totals totals, int minutes) =>
                stale || now - _started < TimeSpan.FromMinutes(minutes) ? null : totals.Work * HashesPerDifficulty / (minutes * 60);
        }
    }

    private void Trim(DateTimeOffset now)
    {
        long oldest = now.ToUnixTimeSeconds() / 60 - 1439;
        foreach (var key in _buckets.Keys.Where(key => key.Minute < oldest).ToArray())
            _buckets.Remove(key);
        foreach (var key in _recent.Where(pair => now - pair.Value > TimeSpan.FromMinutes(3)).Select(pair => pair.Key).ToArray())
            _recent.Remove(key);
        if (_lastOverflow is { } overflow && now - overflow > TimeSpan.FromHours(24))
            _lastOverflow = null;
    }

    private static string ReadAlias(string? username)
    {
        string prefix = Address + ".donate-";
        if (username is null || !username.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        string alias = username[prefix.Length..];
        return PublicAlias.IsMatch(alias) ? alias.ToLowerInvariant() : string.Empty;
    }

    private readonly record struct Totals(double Work, long Shares, double Best)
    {
        public Totals Add(Totals other) => new(Work + other.Work,
            Shares + other.Shares, Math.Max(Best, other.Best));
    }
}

public sealed record FoundationDonationSnapshot(DateTimeOffset GeneratedAtUtc, DateTimeOffset CoverageStartUtc,
    DateTimeOffset? LastAdapterBatchUtc, DateTimeOffset? LastDonationUtc, bool Stale, bool PartialCoverage,
    double? Hashrate5mHs, double? Hashrate1hHs, long AcceptedShares24h, double? BestSubmittedDifficulty24h,
    int ActivePublicDonors1h, FoundationDonor[] Donors);

public sealed record FoundationDonor(string Alias, double? Hashrate1hHs, long AcceptedShares24h, double BestSubmittedDifficulty24h);
