using System.Collections.Concurrent;

namespace WhosHome.Server.Presence;

/// <summary>
/// Whether two people are out together. Compared from each person's latest fix, which the server
/// already holds for routing, so the board learns only that two people are together and never where.
/// </summary>
public static class Companions
{
    /// <summary>How far apart two people can be and still count as in the same place, before the
    /// fixes' own accuracy and any motion between them is allowed for. A parking lot, a restaurant, a
    /// friend's house.</summary>
    public const double TogetherMeters = 150;

    /// <summary>How far apart in time two moving fixes can be and still be compared. A moving iPhone
    /// reports every few seconds, so in practice the gap is tiny; beyond this, where either of them
    /// has got to since is too uncertain to say.</summary>
    public static readonly TimeSpan MovingFixWindow = TimeSpan.FromSeconds(60);

    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> are together, or null when
    /// their fixes cannot be compared.</summary>
    public static bool? Compare(CompanionFix a, CompanionFix b)
    {
        TimeSpan gap;
        if (a.Stopped && b.Stopped)
        {
            // Both said they had stopped, so both are still where their fixes put them, whenever
            // those were taken.
            gap = TimeSpan.Zero;
        }
        else if (a.Stopped || b.Stopped)
        {
            // A stopped person is where their fix put them from then on, so a moving fix taken since
            // can be compared against it directly. One taken before says where the other was
            // before this person stopped, which is not a comparison at all.
            (CompanionFix stopped, CompanionFix moving) = a.Stopped ? (a, b) : (b, a);
            if (moving.TakenUtc < stopped.TakenUtc)
            {
                return null;
            }

            gap = TimeSpan.Zero;
        }
        else
        {
            gap = (a.TakenUtc - b.TakenUtc).Duration();
            if (gap > MovingFixWindow)
            {
                return null;
            }
        }

        // Two phones in one car take their fixes at slightly different moments, and at highway
        // speed a few seconds is a long way. Allowing for the distance covered between the two fixes
        // is what keeps a shared drive reading as together.
        double allowed = TogetherMeters
            + Math.Max(a.AccuracyMeters, b.AccuracyMeters)
            + (Math.Max(a.SpeedMetersPerSecond, b.SpeedMetersPerSecond) * gap.TotalSeconds);

        return GeoMath.DistanceMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude) <= allowed;
    }
}

/// <summary>What <see cref="Companions.Compare"/> needs from one person's latest fix.</summary>
/// <param name="StoppedSinceUtc">When they arrived where they are stopped, or null while moving. Only
/// dates a meeting; <see cref="Companions.Compare"/> does not use it.</param>
public readonly record struct CompanionFix(
    double Latitude,
    double Longitude,
    DateTimeOffset TakenUtc,
    bool Stopped,
    double SpeedMetersPerSecond,
    double AccuracyMeters,
    DateTimeOffset? StoppedSinceUtc = null);

/// <summary>
/// The last verdict for each pair, used while their fixes cannot be compared. Without it, a shared
/// drive would flicker apart whenever one phone went quiet for a minute while the other kept
/// reporting. Held in memory only: after a restart, a pair starts apart until their fixes can next be
/// compared, which for anyone stopped is immediately.
/// </summary>
public sealed class CompanionMemory
{
    private readonly ConcurrentDictionary<(int, int), DateTimeOffset?> _verdicts = new();

    /// <summary>Whether the pair were last judged together.</summary>
    public bool Recall(int a, int b) => Since(a, b) is not null;

    /// <summary>When the pair's current time together began, or null when they are not together.</summary>
    public DateTimeOffset? Since(int a, int b) => _verdicts.TryGetValue(Key(a, b), out DateTimeOffset? since) ? since : null;

    /// <summary>Records a verdict. A pair already together keeps the start it has; a pair newly
    /// together starts at <paramref name="startedUtc"/>.</summary>
    public void Remember(int a, int b, bool together, DateTimeOffset startedUtc) =>
        _verdicts.AddOrUpdate(
            Key(a, b),
            _ => together ? startedUtc : null,
            (_, since) => together ? since ?? startedUtc : null);

    public void Forget(int a, int b) => _verdicts.TryRemove(Key(a, b), out _);

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
}
