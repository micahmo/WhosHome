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

/// <summary>What changed for a pair when the board looked at them again.</summary>
public enum CompanionChange
{
    /// <summary>Nothing worth logging or saving.</summary>
    None,

    /// <summary>Newly together.</summary>
    Met,

    /// <summary>Together again within the grace period, keeping the time together they had.</summary>
    Rejoined,

    /// <summary>No longer together.</summary>
    Parted,
}

/// <summary>One pair's state: when their time together began, and, after they part, when they
/// parted and from what start, for the grace period.</summary>
public readonly record struct CompanionState(
    DateTimeOffset? SinceUtc,
    DateTimeOffset? PartedUtc = null,
    DateTimeOffset? PartedFromSinceUtc = null);

/// <summary>
/// The board's last verdict on each pair, so a pair stays together through fixes that cannot be
/// compared, and keeps when their time together began. The database holds a copy (see
/// <see cref="Data.CompanionPair"/>) that is loaded once after a restart; every transition is
/// decided here, under one lock, so it is logged and saved exactly once even when several board
/// streams look at the same moment.
/// </summary>
public sealed class CompanionMemory
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(int, int), CompanionState> _pairs = [];

    /// <summary>Whether the saved pairs have been loaded since the server started.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Seeds the memory from the database. Only the first call counts, so two streams
    /// starting at once cannot load over pairs the other has already moved on.</summary>
    public void Load(IEnumerable<(int A, int B, CompanionState State)> saved)
    {
        lock (_lock)
        {
            if (IsLoaded)
            {
                return;
            }

            foreach ((int a, int b, CompanionState state) in saved)
            {
                _pairs[Key(a, b)] = state;
            }

            IsLoaded = true;
        }
    }

    /// <summary>Whether the pair were last judged together.</summary>
    public bool Recall(int a, int b) => Since(a, b) is not null;

    /// <summary>When the pair's current time together began, or null when they are not together.</summary>
    public DateTimeOffset? Since(int a, int b)
    {
        lock (_lock)
        {
            return _pairs.TryGetValue(Key(a, b), out CompanionState state) ? state.SinceUtc : null;
        }
    }

    /// <summary>The pair's whole state, for saving, or null when there is nothing to keep.</summary>
    public CompanionState? StateOf(int a, int b)
    {
        lock (_lock)
        {
            return _pairs.TryGetValue(Key(a, b), out CompanionState state) ? state : null;
        }
    }

    /// <summary>
    /// Records a verdict made from fixes taken up to <paramref name="observedUtc"/>. A pair already
    /// together keeps the start it has. A pair newly together starts at <paramref name="startedUtc"/>,
    /// unless they parted no more than <paramref name="grace"/> before, in which case the split is
    /// forgiven and they keep the start they parted from.
    /// </summary>
    public CompanionChange Remember(
        int a,
        int b,
        bool together,
        DateTimeOffset startedUtc,
        DateTimeOffset observedUtc,
        TimeSpan grace)
    {
        lock (_lock)
        {
            (int, int) key = Key(a, b);
            _pairs.TryGetValue(key, out CompanionState state);

            if (together)
            {
                if (state.SinceUtc is not null)
                {
                    return CompanionChange.None;
                }

                if (state is { PartedUtc: { } parted, PartedFromSinceUtc: { } previous }
                    && observedUtc - parted <= grace)
                {
                    _pairs[key] = new CompanionState(previous);
                    return CompanionChange.Rejoined;
                }

                _pairs[key] = new CompanionState(startedUtc);
                return CompanionChange.Met;
            }

            if (state.SinceUtc is { } since)
            {
                _pairs[key] = new CompanionState(null, observedUtc, since);
                return CompanionChange.Parted;
            }

            return CompanionChange.None;
        }
    }

    /// <summary>Drops the pair entirely, with no grace: someone got home or their phone went quiet.
    /// Returns what was there, so the caller can log the end and delete the saved row.</summary>
    public CompanionState? Forget(int a, int b)
    {
        lock (_lock)
        {
            return _pairs.Remove(Key(a, b), out CompanionState state) ? state : null;
        }
    }

    public static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
}
