using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WhosHome.Server.Configuration;
using WhosHome.Server.Data;
using WhosHome.Server.Routing;

namespace WhosHome.Server.Presence;

public class PresenceService(
    WhosHomeContext context,
    OsrmClient routing,
    IOptions<WhosHomeOptions> options,
    TimeProvider timeProvider,
    CompanionMemory companions,
    ILogger<PresenceService> logger)
{
    private readonly WhosHomeOptions _options = options.Value;

    /// <summary>A phone clock running fast stamps a fix after it arrived, so the original of a
    /// repeated fix can have been received slightly before its own timestamp. Phones here have run
    /// seconds fast, never minutes.</summary>
    private static readonly TimeSpan ResendClockSlack = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Records a report, computing and storing the distance. The raw fix overwrites the one on
    /// the person rather than being appended anywhere, so nothing accumulates. Returns null for a
    /// fix already recorded, which counts as contact and nothing more.
    /// </summary>
    public async Task<RecordedReport?> RecordAsync(
        Person person,
        double latitude,
        double longitude,
        DateTimeOffset reportedUtc,
        double? accuracyMeters,
        double? batteryPercent,
        double? speedMetersPerSecond,
        bool? isCharging,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(person);

        // The client resends a fix whose upload it could not confirm, with the same timestamp. A
        // repeat has moved 0 m from itself, and a fix that went nowhere reads as stopped, so each
        // one briefly took "On the move" off a card and split people driving together. It is
        // proof the phone is alive and nothing else.
        bool resent = await context.Reports.AnyAsync(
            candidate => candidate.PersonId == person.Id
                && candidate.ReceivedUtc >= reportedUtc - ResendClockSlack
                && candidate.ReportedUtc == reportedUtc,
            cancellationToken);
        if (resent)
        {
            person.LastSeenUtc = timeProvider.GetUtcNow();
            await context.SaveChangesAsync(cancellationToken);
            return null;
        }

        double distanceMeters = GeoMath.DistanceMeters(
            latitude,
            longitude,
            _options.HomeLatitude,
            _options.HomeLongitude);

        PresenceState previousState = person.LastState;
        PresenceState currentState = Classify(distanceMeters);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset takenUtc = TakenAt(reportedUtc, now);

        // Movement is measured against the previous fix rather than against home, so someone
        // driving in a circle still reads as moving.
        double? movedMeters = person.LastLatitude is null || person.LastLongitude is null
            ? null
            : GeoMath.DistanceMeters(latitude, longitude, person.LastLatitude.Value, person.LastLongitude.Value);

        // The device's own figure when it offers one, since it comes from the GPS rather than from
        // arithmetic. iOS supplies it consistently and Android only on some fixes, so the fallback
        // has to exist. It is also the safer of the two during a buffered upload: a phone flushing a
        // backlog delivers several positions in the same second, and distance over interval then
        // works out at thousands of metres per second.
        double? effectiveSpeed = speedMetersPerSecond ?? ComputeSpeed(movedMeters, person.LastFixUtc, now);
        bool isMoving = IsMoving(effectiveSpeed, movedMeters, accuracyMeters);

        // Measured from where the clock started, not from the previous fix. Consecutive fixes while
        // driving are only tens of metres apart, so a per-fix comparison never fires however far the
        // journey goes, and the clock would keep counting from wherever it last happened to reset.
        double? metersFromAnchor = person.StationaryLatitude is null || person.StationaryLongitude is null
            ? null
            : GeoMath.DistanceMeters(
                latitude,
                longitude,
                person.StationaryLatitude.Value,
                person.StationaryLongitude.Value);

        // The gap has to clear the threshold by more than the fix's own margin of error, or a bad
        // reading relocates someone who never moved. A phone sitting indoors drifted across a 143 m
        // band on fixes accurate to 100 m, and one landed far enough from the anchor to restart the
        // clock and discard two hours and eleven minutes of real dwell. A fix that cannot resolve
        // 200 m has no business deciding whether 200 m happened: the same reasoning as the speed
        // veto further down, applied to distance rather than to speed.
        bool hasRelocated =
            metersFromAnchor > _options.MovementThresholdMeters + (accuracyMeters ?? 0);

        // Relocating restarts the clock; moving does not. Speed says what someone is doing this
        // instant, and a single reading is a poor reason to rewrite how long they have been
        // somewhere: a phone at rest indoors reported 2 m/s and reset a clock that had legitimately
        // been running for forty minutes. Distance from the anchor is the durable question, and
        // pacing around the house cannot answer it wrongly.
        //
        // Dated by the device for the same reason as the crossing below: a phone that uploads a
        // backlog would otherwise start the clock when the backlog arrived, and a stop that began
        // during the outage would lose everything up to the upload.
        if (person.StationarySinceUtc is null || metersFromAnchor is null || hasRelocated)
        {
            // Coming back to somewhere they had settled resumes that stop rather than starting a new
            // one. A walk to lunch or a quick trip to another site took someone just past the
            // threshold and restarted a clock that had been running all day, so a card read
            // "stopped for under a minute" for someone who had been at work since half past eight.
            // "Back" uses the same test as "still here": within the threshold of the old anchor,
            // allowing for this fix's accuracy.
            bool returning = person.PreviousStopLatitude is not null
                && person.PreviousStopLongitude is not null
                && person.PreviousStopSinceUtc is not null
                && takenUtc - person.PreviousStopLeftUtc <= _options.ResumeWithin
                && GeoMath.DistanceMeters(
                    latitude,
                    longitude,
                    person.PreviousStopLatitude.Value,
                    person.PreviousStopLongitude.Value)
                    <= _options.MovementThresholdMeters + (accuracyMeters ?? 0);
            (double? backLatitude, double? backLongitude, DateTimeOffset? backSince, DateTimeOffset? leftUtc) =
                (person.PreviousStopLatitude, person.PreviousStopLongitude, person.PreviousStopSinceUtc, person.PreviousStopLeftUtc);

            // The stop being left, if it was one worth coming back to. Remembered after the check
            // above, so leaving a short stop on the way back does not erase the long one.
            //
            // Never home, or anywhere close enough to be mistaken for it. Home has its own timer, and
            // a phone coming home often reports first from just outside the radius, which would read
            // "stopped for three days" on someone pulling into the driveway.
            if (person.StationarySinceUtc is { } leavingSince
                && person.StationaryLatitude is { } leavingLatitude
                && person.StationaryLongitude is { } leavingLongitude
                && takenUtc - leavingSince >= _options.ResumableStop
                && GeoMath.DistanceMeters(
                    leavingLatitude,
                    leavingLongitude,
                    _options.HomeLatitude,
                    _options.HomeLongitude)
                    > _options.HomeRadiusMeters + _options.MovementThresholdMeters)
            {
                person.PreviousStopLatitude = person.StationaryLatitude;
                person.PreviousStopLongitude = person.StationaryLongitude;
                person.PreviousStopSinceUtc = leavingSince;
                person.PreviousStopLeftUtc = takenUtc;
            }
            else if (returning)
            {
                person.PreviousStopLatitude = null;
                person.PreviousStopLongitude = null;
                person.PreviousStopSinceUtc = null;
                person.PreviousStopLeftUtc = null;
            }

            if (returning)
            {
                logger.LogInformation(
                    "Resumed {Name}'s stop from {Since:h:mm tt} after {Away:F0} min away.",
                    person.Name,
                    backSince!.Value.ToLocalTime(),
                    (takenUtc - leftUtc!.Value).TotalMinutes);
                person.StationarySinceUtc = backSince;
                person.StationaryLatitude = backLatitude;
                person.StationaryLongitude = backLongitude;
            }
            else
            {
                person.StationarySinceUtc = takenUtc;
                person.StationaryLatitude = latitude;
                person.StationaryLongitude = longitude;
            }

            person.StationaryAnchoredUtc = takenUtc;
        }

        // Dated by the device, like the notification for the same crossing, so a phone that
        // buffered its way out of signal dates the departure to when it happened rather than to when
        // the backlog arrived. Capped at the present, because a phone clock running fast would
        // otherwise date it into the future and the card would count up from below zero.
        if (previousState != PresenceState.Unknown
            && (previousState == PresenceState.Home) != (currentState == PresenceState.Home))
        {
            person.CrossedHomeUtc = takenUtc;
        }

        person.LastLatitude = latitude;
        person.LastLongitude = longitude;
        person.LastState = currentState;
        person.LastSeenUtc = now;
        person.LastFixUtc = now;

        // Only worth asking when they are actually somewhere else. "0 minutes away" for someone
        // sitting at home is not information, and skipping it halves the routing traffic.
        RouteEstimate? route = currentState == PresenceState.Home
            ? null
            : await routing.TryGetDriveHomeAsync(latitude, longitude, cancellationToken);

        PositionReport report = new()
        {
            PersonId = person.Id,
            ReportedUtc = reportedUtc,
            ReceivedUtc = now,
            DistanceMeters = distanceMeters,
            TravelSeconds = route?.Seconds,
            TravelMeters = route?.Meters,
            MovedMeters = movedMeters,
            // The effective one, so the board reads the same number this decision was made on.
            SpeedMetersPerSecond = effectiveSpeed,
            AccuracyMeters = accuracyMeters,
            BatteryPercent = batteryPercent,
            IsCharging = isCharging,
        };

        context.Reports.Add(report);
        await context.SaveChangesAsync(cancellationToken);

        return new RecordedReport(distanceMeters, previousState, currentState);
    }

    /// <summary>
    /// Records a check-in: the client saying it is alive and, because it only sends these once its
    /// own stop detection has fired, that it has stopped. With stop detection enabled a stationary
    /// phone goes quiet, so these are the only thing separating a parked phone from a lost one.
    /// No report row is written, because nothing about the position has changed.
    /// </summary>
    public async Task RecordCheckInAsync(Person person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(person);

        person.LastCheckInUtc = timeProvider.GetUtcNow();
        await RecordContactAsync(person, cancellationToken);
    }

    /// <summary>
    /// Records contact and nothing more, for a fix too imprecise to place anyone. It proves the
    /// device is alive, which is all a check-in proves too, but unlike a check-in it says nothing
    /// about whether the device has stopped: a phone can answer with a cell-tower estimate at any
    /// point in a journey.
    /// </summary>
    public async Task RecordContactAsync(Person person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(person);

        person.LastSeenUtc = timeProvider.GetUtcNow();
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PresenceView>> GetPresenceAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        // Not alphabetical, so the board stays put as the household grows. SortOrder starts as the
        // order people were added and is whatever the admin has since dragged it to. Id breaks
        // ties, which only arise if two rows are somehow written the same position.
        List<Person> people = await context.People
            .AsNoTracking()
            .OrderBy(person => person.SortOrder)
            .ThenBy(person => person.Id)
            .ToListAsync(cancellationToken);

        List<PresenceView> views = new(people.Count);
        List<CompanionFix?> fixes = new(people.Count);

        // A household is a handful of rows, so a query per person is clearer than fighting
        // EF over a grouped "latest per person" translation.
        foreach (Person person in people)
        {
            PositionReport? latest = await context.Reports
                .AsNoTracking()
                .Where(report => report.PersonId == person.Id)
                .OrderByDescending(report => report.ReceivedUtc)
                .FirstOrDefaultAsync(cancellationToken);

            double? heldTravelSeconds = await HeldTravelSecondsAsync(person, latest, now, cancellationToken);

            PresenceView view = BuildView(person, latest, heldTravelSeconds, now);
            views.Add(view);
            fixes.Add(CompanionFixFor(person, latest, view));
        }

        if (!companions.IsLoaded)
        {
            List<CompanionPair> saved = await context.CompanionPairs.AsNoTracking().ToListAsync(cancellationToken);
            companions.Load(saved.Select(pair => (
                pair.FirstPersonId,
                pair.SecondPersonId,
                new CompanionState(pair.TogetherSinceUtc, pair.PartedUtc, pair.PartedFromSinceUtc))));
        }

        List<(int A, int B)> changed = [];
        List<PresenceView> grouped = GroupCompanions(views, fixes, now, changed);
        if (changed.Count > 0)
        {
            await SaveCompanionsAsync(changed, cancellationToken);
        }

        return grouped;
    }

    /// <summary>
    /// Writes the pairs whose state changed to the database, so a restart picks up where the board
    /// left off. Only transitions get here, a few a day, never every board refresh. A failure is
    /// logged and otherwise ignored: the board is already right in memory, and the next transition
    /// writes the pair again.
    /// </summary>
    private async Task SaveCompanionsAsync(List<(int A, int B)> changed, CancellationToken cancellationToken)
    {
        try
        {
            foreach ((int a, int b) in changed)
            {
                (int first, int second) = CompanionMemory.Key(a, b);
                CompanionPair? row = await context.CompanionPairs.SingleOrDefaultAsync(
                    pair => pair.FirstPersonId == first && pair.SecondPersonId == second,
                    cancellationToken);

                if (companions.StateOf(a, b) is not { } state)
                {
                    if (row is not null)
                    {
                        context.CompanionPairs.Remove(row);
                    }

                    continue;
                }

                if (row is null)
                {
                    row = new CompanionPair { FirstPersonId = first, SecondPersonId = second };
                    context.CompanionPairs.Add(row);
                }

                row.TogetherSinceUtc = state.SinceUtc;
                row.PartedUtc = state.PartedUtc;
                row.PartedFromSinceUtc = state.PartedFromSinceUtc;
            }

            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(exception, "Could not save who is together; the board is unaffected.");
        }
    }

    /// <summary>
    /// The latest fix in the form <see cref="Companions"/> compares, or null for anyone who cannot be
    /// out with someone right now. Home is excluded because the card already says who is there
    /// together, and a stale card because its last fix no longer says where anyone is.
    /// </summary>
    private CompanionFix? CompanionFixFor(Person person, PositionReport? latest, PresenceView view)
    {
        if (latest is null
            || view.IsStale
            || view.State is PresenceState.Home or PresenceState.Unknown
            || person.LastLatitude is null
            || person.LastLongitude is null)
        {
            return null;
        }

        // The same reading of "stopped" as the dwell line: the last fix said so, or a check-in has
        // said so since.
        bool stopped = !IsMoving(latest.SpeedMetersPerSecond, latest.MovedMeters, latest.AccuracyMeters)
            || CheckedInSinceLastFix(person, latest);

        return new CompanionFix(
            person.LastLatitude.Value,
            person.LastLongitude.Value,
            TakenAt(latest.ReportedUtc, latest.ReceivedUtc),
            stopped,
            latest.SpeedMetersPerSecond ?? 0,
            latest.AccuracyMeters ?? 0,
            // When they arrived this time, not the stop's resumed start: someone who stepped away and
            // came back was apart from anyone there in between.
            stopped ? person.StationaryAnchoredUtc ?? person.StationarySinceUtc : null);
    }

    /// <summary>
    /// Pairs up everyone who is out together and joins the pairs into groups, so three people in one
    /// car are one group even if one pair's fixes happen not to be comparable. Groups are numbered in
    /// board order, by their first member, so a group keeps its number, and the card its color, while
    /// other people come and go.
    /// </summary>
    private List<PresenceView> GroupCompanions(
        List<PresenceView> views,
        List<CompanionFix?> fixes,
        DateTimeOffset now,
        List<(int A, int B)> changed)
    {
        int[] root = Enumerable.Range(0, views.Count).ToArray();
        DateTimeOffset?[] togetherSince = new DateTimeOffset?[views.Count];
        int Find(int index) => root[index] == index ? index : root[index] = Find(root[index]);

        for (int i = 0; i < views.Count; i++)
        {
            for (int j = i + 1; j < views.Count; j++)
            {
                int a = views[i].PersonId;
                int b = views[j].PersonId;

                if (fixes[i] is not { } first || fixes[j] is not { } second)
                {
                    if (companions.Forget(a, b) is { } forgotten)
                    {
                        changed.Add((a, b));
                        if (forgotten.SinceUtc is not null)
                        {
                            logger.LogInformation(
                                "{First} and {Second} are no longer together: {Reason}.",
                                views[i].Name,
                                views[j].Name,
                                WhyNotComparable(fixes[i] is null ? views[i] : views[j]));
                        }
                    }

                    continue;
                }

                if (Companions.Compare(first, second) is { } verdict)
                {
                    DateTimeOffset observedUtc = first.TakenUtc > second.TakenUtc ? first.TakenUtc : second.TakenUtc;
                    DateTimeOffset? partedUtc = companions.StateOf(a, b)?.PartedUtc;
                    CompanionChange change = companions.Remember(
                        a,
                        b,
                        verdict,
                        MetUtc(first, second),
                        observedUtc,
                        _options.TogetherGrace);

                    if (change != CompanionChange.None)
                    {
                        changed.Add((a, b));

                        // Distances and times only, like every other line here: never coordinates.
                        double apartMeters = GeoMath.DistanceMeters(
                            first.Latitude,
                            first.Longitude,
                            second.Latitude,
                            second.Longitude);
                        double gapSeconds = Math.Abs((first.TakenUtc - second.TakenUtc).TotalSeconds);
                        switch (change)
                        {
                            case CompanionChange.Met:
                                logger.LogInformation(
                                    "{First} and {Second} are together, {Apart:F0} m apart, since {Since:h:mm tt}.",
                                    views[i].Name,
                                    views[j].Name,
                                    apartMeters,
                                    companions.Since(a, b)!.Value.ToLocalTime());
                                break;
                            case CompanionChange.Rejoined:
                                logger.LogInformation(
                                    "{First} and {Second} are together again after {Split:F0} s apart, {Apart:F0} m apart; still together since {Since:h:mm tt}.",
                                    views[i].Name,
                                    views[j].Name,
                                    (observedUtc - partedUtc!.Value).TotalSeconds,
                                    apartMeters,
                                    companions.Since(a, b)!.Value.ToLocalTime());
                                break;
                            case CompanionChange.Parted:
                                logger.LogInformation(
                                    "{First} and {Second} are apart: {Apart:F0} m between fixes {Gap:F0} s apart, {FirstState} and {SecondState}.",
                                    views[i].Name,
                                    views[j].Name,
                                    apartMeters,
                                    gapSeconds,
                                    first.Stopped ? "stopped" : "moving",
                                    second.Stopped ? "stopped" : "moving");
                                break;
                        }
                    }
                }

                if (companions.Since(a, b) is { } since)
                {
                    root[Find(j)] = Find(i);

                    // Each card counts from its own longest pairing, so someone who joins a pair
                    // later shows their own time, not the pair's.
                    togetherSince[i] = togetherSince[i] is { } earlierI && earlierI < since ? earlierI : since;
                    togetherSince[j] = togetherSince[j] is { } earlierJ && earlierJ < since ? earlierJ : since;
                }
            }
        }

        Dictionary<int, int> groupNumbers = [];
        List<PresenceView> grouped = new(views.Count);
        for (int i = 0; i < views.Count; i++)
        {
            List<string> others = [];
            for (int j = 0; j < views.Count; j++)
            {
                if (j != i && Find(j) == Find(i))
                {
                    others.Add(views[j].Name);
                }
            }

            if (others.Count == 0)
            {
                grouped.Add(views[i]);
                continue;
            }

            if (!groupNumbers.TryGetValue(Find(i), out int number))
            {
                number = groupNumbers.Count;
                groupNumbers[Find(i)] = number;
            }

            grouped.Add(views[i] with
            {
                TogetherWith = others,
                TogetherGroup = number,
                TogetherSeconds = togetherSince[i] is { } since
                    ? Math.Max(0, (now - since).TotalSeconds)
                    : null,
            });
        }

        return grouped;
    }

    /// <summary>Why someone's card cannot be compared with anyone's, for the log.</summary>
    private static string WhyNotComparable(PresenceView view) => view switch
    {
        { State: PresenceState.Home } => $"{view.Name} got home",
        { IsStale: true } => $"{view.Name}'s phone went quiet",
        _ => $"{view.Name} has no usable position",
    };

    /// <summary>
    /// When a pair first judged together began being together, as best their fixes can say. Two
    /// people stopped in one place have been together since the later of them arrived. Otherwise the later of the two
    /// fixes is the first evidence there is. A pair already together keeps its earlier start, so a
    /// shared drive that ends at a shared stop counts from the drive.
    /// </summary>
    private static DateTimeOffset MetUtc(CompanionFix first, CompanionFix second) =>
        first.StoppedSinceUtc is { } a && second.StoppedSinceUtc is { } b
            ? (a > b ? a : b)
            : (first.TakenUtc > second.TakenUtc ? first.TakenUtc : second.TakenUtc);

    /// <summary>
    /// The drive-home estimate carried from an earlier fix, for when the newest one has none because
    /// its coordinate snapped too far from any road to trust. Nothing about where the person is has
    /// changed, so while they are still at the same stop the last estimate taken there is still true.
    /// Null when there is nothing worth carrying, in which case the card simply shows distance.
    ///
    /// Bounded to the current anchor, not to a distance from home: distance from home is a radius,
    /// and two places the same distance out have different drives, so only "they have not left this
    /// spot" keeps the estimate honest. <see cref="Person.StationarySinceUtc"/> resets the instant
    /// they relocate, so any report taken at or after it was taken here. "Taken" by the same clock
    /// the anchor is dated with, the phone's capped at arrival: in a buffered upload a fix from the
    /// previous spot can arrive after the anchor's phone time, so filtering on arrival alone would
    /// carry that spot's drive over. Bounded again to
    /// <see cref="WhosHomeOptions.StaleAfter"/>, past which the card stops asserting anything current
    /// anyway. Skipped at home, where routing never runs, or a just-cleared away route would print a
    /// drive time on someone sitting in the house.
    /// </summary>
    private async Task<double?> HeldTravelSecondsAsync(
        Person person,
        PositionReport? latest,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (latest is null
            || latest.TravelSeconds is not null
            || person.StationarySinceUtc is null
            || Classify(latest.DistanceMeters) == PresenceState.Home)
        {
            return null;
        }

        // From when this anchor was set rather than from the stop's start: after a return the clock
        // resumes from the morning, but fixes taken while they were away were taken somewhere else.
        DateTimeOffset anchor = person.StationaryAnchoredUtc ?? person.StationarySinceUtc.Value;
        PositionReport? lastRouted = await context.Reports
            .AsNoTracking()
            .Where(report => report.PersonId == person.Id
                && report.TravelSeconds != null
                && report.ReportedUtc >= anchor
                && report.ReceivedUtc >= anchor)
            .OrderByDescending(report => report.ReceivedUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (lastRouted is null || now - lastRouted.ReceivedUtc > _options.StaleAfter)
        {
            return null;
        }

        return lastRouted.TravelSeconds;
    }

    private PresenceView BuildView(
        Person person,
        PositionReport? latest,
        double? heldTravelSeconds,
        DateTimeOffset now)
    {
        if (latest is null)
        {
            // Possible to have heard from a device before it ever sent a position, so contact
            // still decides staleness here rather than assuming the worst.
            return new PresenceView
            {
                PersonId = person.Id,
                Name = person.Name,
                State = PresenceState.Unknown,
                IsMoving = false,
                LastSeenUtc = person.LastSeenUtc,
                AgeSeconds = person.LastSeenUtc is null ? null : (now - person.LastSeenUtc.Value).TotalSeconds,
                IsStale = person.LastSeenUtc is null || now - person.LastSeenUtc.Value > _options.StaleAfter,
            };
        }

        // Age is time since the device last made contact, not since it last moved. A stationary
        // phone heartbeats without sending a position, so measuring from the last report would call
        // someone stale for the ordinary act of sitting still.
        TimeSpan age = now - (person.LastSeenUtc ?? latest.ReceivedUtc);

        // Movement expires, because it describes this moment and is read off a report that may be
        // old. Measured from the report rather than from last contact, since a check-in carries no
        // position and so says nothing about whether anyone is still going anywhere.
        bool movingWhenLastSeen = IsMoving(
            latest.SpeedMetersPerSecond,
            latest.MovedMeters,
            latest.AccuracyMeters);

        // The client checks in once its own stop detection has fired, so one arriving well after the
        // last position is the device saying it has parked since. That is the missing evidence
        // wherever the final fix of a journey was taken while still rolling, which with stop
        // detection is most of them: the next position may not arrive until they leave again, so
        // without this an ordinary day at work has no dwell on it at all.
        //
        // "Well after" rather than merely after, because a waking iPhone sends a heartbeat and a
        // position in the same breath, and the heartbeat can land second. One did so while its
        // owner drove at 9.26 m/s, and reading it as a stop took "On the move" off a card that had
        // just earned it. Requiring the gap to exceed the movement claim's own lifetime says what
        // is actually meant: a check-in speaks for the time after we stopped believing the fix,
        // never against a fix we still believe.
        bool checkedInSinceLastFix = CheckedInSinceLastFix(person, latest);

        // The claim runs from when the fix was taken, not from when it arrived. The last fix of a
        // buffered drive can land minutes after it was taken, and timing the claim from the upload
        // would keep "On the move" up for that long after they stopped. The check-in test above
        // stays on arrival times, since the race it guards against is two messages landing
        // together, which only the server's clock can see.
        bool isMoving = movingWhenLastSeen
            && !checkedInSinceLastFix
            && now - TakenAt(latest.ReportedUtc, latest.ReceivedUtc) <= _options.MovingClaimLifetime;

        // A stop is not worth describing until it has held. The anchor resets all through a journey,
        // so mid-drive the clock has always only just started, and one slow fix is enough to present
        // that as a stop rather than as the traffic light it usually is. Waiting also means every
        // duration the board shows is one worth reading.
        bool dwellHasHeld = person.StationarySinceUtc is not null
            && now - person.StationarySinceUtc.Value >= _options.DwellDebounce;

        // Gated on what the last report said rather than on isMoving, which also goes false when a
        // movement claim simply ages out. Those are different facts: one is a device saying it has
        // stopped, the other is us running out of evidence. Only the first is grounds for saying
        // anyone stopped, or for dating it. A phone with no signal keeps taking fixes and queues
        // them, so from here it is indistinguishable from a parked car, and the anchor it would be
        // dated from is the last time they travelled rather than the moment they stopped.
        DateTimeOffset? dwellSince = (movingWhenLastSeen && !checkedInSinceLastFix) || !dwellHasHeld
            ? null
            : person.StationarySinceUtc;

        // A fix inside the home radius that said "moving", followed by silence, is how a departure
        // usually looks from here: an iPhone gets one fix out as they set off, then holds the rest
        // until the drive is over. While the movement claim is fresh the card says "On the move"
        // beside the time home, which is honest. Once it expires with nothing heard since, "home
        // for three hours" would assert they stayed when the last word was that they were going,
        // so the duration is withheld until a later fix or check-in settles it. Dwell already
        // declines to date a stop in this situation, so the card is plain "Home" as it was before
        // the crossing time existed.
        bool departureUnresolved = Classify(latest.DistanceMeters) == PresenceState.Home
            && movingWhenLastSeen
            && !checkedInSinceLastFix
            && !isMoving;
        DateTimeOffset? crossedHome = departureUnresolved ? null : person.CrossedHomeUtc;

        // The last known state is always reported, however old. Discarding it would throw away
        // real information; the UI shows the age alongside.
        return new PresenceView
        {
            PersonId = person.Id,
            Name = person.Name,
            State = Classify(latest.DistanceMeters),
            DistanceMeters = latest.DistanceMeters,
            TravelSeconds = latest.TravelSeconds ?? heldTravelSeconds,
            TravelMeters = latest.TravelMeters,
            TravelEstimateHeld = latest.TravelSeconds is null && heldTravelSeconds is not null,
            IsMoving = isMoving,
            StationarySeconds = dwellSince is null ? null : (now - dwellSince.Value).TotalSeconds,
            StationarySinceUtc = dwellSince,
            CrossedHomeUtc = crossedHome,
            SinceCrossedHomeSeconds = crossedHome is null ? null : (now - crossedHome.Value).TotalSeconds,
            LastSeenUtc = person.LastSeenUtc ?? latest.ReceivedUtc,
            AgeSeconds = age.TotalSeconds,
            IsStale = age > _options.StaleAfter,
            BatteryPercent = latest.BatteryPercent,
            IsCharging = latest.IsCharging,
        };
    }

    /// <summary>
    /// Speed decides this, because distance between fixes cannot: a car reporting every five seconds
    /// moves under a hundred metres per fix, which is less than the noise floor a stationary phone
    /// produces over five minutes. Raw distance survives only for the first fix after a gap, where
    /// there is no interval to divide by.
    /// <para>
    /// Distance does get one job: vetoing a speed its own position contradicts.
    /// </para>
    /// </summary>
    private bool IsMoving(double? speedMetersPerSecond, double? movedMeters, double? accuracyMeters)
    {
        // A fix that went no further than its own margin of error has not established that anything
        // moved, so nothing it claims about speed is worth acting on. The platform's speed field has
        // been wrong in both directions: 0.01 m/s from a phone accelerating away from the house, and
        // 21.89 m/s from one parked overnight that had moved a single metre on a 3 m fix. Only the
        // second is caught here, and only because the position contradicted it outright.
        //
        // Real travel never trips this. Driving steps are 75 to 90 m against 2 to 10 m of accuracy,
        // two orders of magnitude clear of the test.
        if (movedMeters is not null && accuracyMeters is not null && movedMeters < accuracyMeters)
        {
            return false;
        }

        if (speedMetersPerSecond is not null)
        {
            return speedMetersPerSecond > _options.MovingSpeedMetersPerSecond;
        }

        return movedMeters > _options.MovementThresholdMeters;
    }

    private bool CheckedInSinceLastFix(Person person, PositionReport latest)
    {
        return person.LastCheckInUtc > latest.ReceivedUtc + _options.MovingClaimLifetime;
    }

    /// <summary>When the phone took a fix, by its own clock, capped at when the fix arrived. The cap
    /// is for a phone clock running fast, which would otherwise date events into the future and
    /// have clocks count up from below zero.</summary>
    private static DateTimeOffset TakenAt(DateTimeOffset reportedUtc, DateTimeOffset receivedUtc)
    {
        return reportedUtc < receivedUtc ? reportedUtc : receivedUtc;
    }

    /// <summary>
    /// Speed between two fixes. Null when there is nothing to measure against, or when the two
    /// arrived in the same instant, which would divide by zero and report an infinite speed.
    /// </summary>
    private static double? ComputeSpeed(double? movedMeters, DateTimeOffset? previousFixUtc, DateTimeOffset now)
    {
        if (movedMeters is null || previousFixUtc is null)
        {
            return null;
        }

        double seconds = (now - previousFixUtc.Value).TotalSeconds;
        if (seconds <= 0)
        {
            return null;
        }

        return movedMeters.Value / seconds;
    }

    private PresenceState Classify(double distanceMeters)
    {
        if (distanceMeters <= _options.HomeRadiusMeters)
        {
            return PresenceState.Home;
        }

        if (distanceMeters <= _options.NearbyRadiusMeters)
        {
            return PresenceState.Nearby;
        }

        return PresenceState.Away;
    }
}
