using WhosHome.Server.Presence;

namespace WhosHome.Tests;

/// <summary>
/// Every scenario here happened. They are the cases that made the presence rules what they are, so
/// the point of running them together is that a change made for one cannot quietly break another.
/// Each test names the situation and cites the reading that produced it.
/// </summary>
public class PresenceScenarios
{
    // ---- Driving ----

    [Fact]
    public async Task Driving_reads_as_moving_and_claims_no_dwell()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 20);
        harness.Advance(TimeSpan.FromSeconds(5));
        await harness.FixAsync(5_100, speedMetersPerSecond: 20);

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsMoving);
        Assert.Null(view.StationarySeconds);
    }

    [Fact]
    public async Task Movement_stops_being_believed_once_the_claim_outlives_its_report()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 20);
        harness.Advance(harness.Options.MovingClaimLifetime + TimeSpan.FromMinutes(1));

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsMoving);
    }

    // ---- Arriving ----

    [Fact]
    public async Task An_arrival_claims_no_duration_until_the_stop_has_held()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(3_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(2));
        await harness.FixAsync(50, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsMoving);
        Assert.Null(view.StationarySeconds);
    }

    [Fact]
    public async Task An_arrival_reports_its_duration_once_the_stop_has_held()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(3_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(2));
        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(harness.Options.DwellDebounce + TimeSpan.FromMinutes(1));

        PresenceView view = await harness.ViewAsync();

        Assert.NotNull(view.StationarySeconds);
        Assert.Equal(
            (harness.Options.DwellDebounce + TimeSpan.FromMinutes(1)).TotalSeconds,
            view.StationarySeconds!.Value,
            precision: 0);
    }

    [Fact]
    public async Task A_dwell_keeps_counting_through_a_long_silence()
    {
        // Two iPhones arrived home, went quiet as iOS does, and were still correctly showing a
        // twelve hour dwell the next morning.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(12));

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsStale);
        Assert.NotNull(view.StationarySeconds);
        Assert.Equal(TimeSpan.FromHours(12).TotalSeconds, view.StationarySeconds!.Value, precision: 0);
    }

    // ---- Fixes that lie ----

    [Fact]
    public async Task One_slow_fix_mid_journey_does_not_become_a_stop()
    {
        // A traffic light, or any single reading below the moving threshold while driving.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 20);
        harness.Advance(TimeSpan.FromSeconds(30));
        await harness.FixAsync(4_500, speedMetersPerSecond: 0.5);

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsMoving);
        Assert.Null(view.StationarySeconds);
    }

    [Fact]
    public async Task A_waking_fix_reading_zero_while_driving_does_not_become_a_stop()
    {
        // Observed: a phone waking after fourteen hours reported 0.01 m/s at 32 m accuracy while
        // its owner drove away from the house, corrected 52 seconds later by a fix reading 5.3 m/s.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(14));
        await harness.FixAsync(336, speedMetersPerSecond: 0.01, accuracyMeters: 32);

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.StationarySeconds);
    }

    [Fact]
    public async Task A_speed_the_fixs_own_position_contradicts_is_ignored()
    {
        // Observed: 21.89 m/s from a phone parked at home overnight that had moved one metre on a
        // three metre fix. Believing it erased the arrival line from a stale card.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(6));
        await harness.FixAsync(51, speedMetersPerSecond: 21.89, accuracyMeters: 3);

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsMoving);
        Assert.NotNull(view.StationarySeconds);
    }

    [Fact]
    public async Task The_same_absurd_speed_still_counts_when_the_phone_really_moved()
    {
        // The veto must only fire on a self-contradictory fix, never on real travel.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(5));
        await harness.FixAsync(3_000, speedMetersPerSecond: 21.89, accuracyMeters: 5);

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsMoving);
        Assert.Null(view.StationarySeconds);
    }

    // ---- Silence ----

    [Fact]
    public async Task A_dead_zone_after_a_moving_fix_claims_nothing_at_all()
    {
        // Observed: two phones lost signal at 26.9 km doing 19.5 m/s and kept driving for ten more
        // minutes. The board had been announcing a stop the whole time.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromSeconds(30));
        await harness.FixAsync(26_900, speedMetersPerSecond: 19.5);
        harness.Advance(TimeSpan.FromMinutes(40));

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsMoving);
        Assert.Null(view.StationarySeconds);
        Assert.Null(view.StationarySinceUtc);
    }

    [Fact]
    public async Task A_check_in_after_a_moving_fix_restores_the_dwell()
    {
        // The commonest Android day: the last fix of the commute is taken while still rolling into
        // the car park, and stop detection means no further position arrives until home time.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(30_000, speedMetersPerSecond: 12);
        harness.Advance(TimeSpan.FromSeconds(20));
        await harness.FixAsync(32_794, speedMetersPerSecond: 5.59, accuracyMeters: 20);

        harness.Advance(TimeSpan.FromMinutes(20));
        await harness.CheckInAsync();

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsMoving);
        Assert.NotNull(view.StationarySeconds);
        Assert.Equal(TimeSpan.FromMinutes(20).TotalSeconds, view.StationarySeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_check_in_in_the_same_breath_as_a_moving_fix_proves_nothing()
    {
        // A waking iPhone sends a heartbeat and a position together. Observed: both logged in the
        // same second while its owner drove at 9.26 m/s, which cleared the movement claim and put
        // a stopped card on the board. A check-in speaks for the time after a fix stops being
        // believed, never against one still fresh.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(10));
        await harness.FixAsync(300, speedMetersPerSecond: 9.26, accuracyMeters: 10);

        harness.Advance(TimeSpan.FromSeconds(1));
        await harness.CheckInAsync();

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsMoving);
        Assert.Null(view.StationarySeconds);
    }

    [Fact]
    public async Task A_fix_rejected_for_poor_accuracy_is_not_a_check_in()
    {
        // It proves the device is alive and nothing else. A phone can answer with a cell tower
        // estimate at any point in a journey, and one did so mid-drive.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromSeconds(30));
        await harness.FixAsync(26_900, speedMetersPerSecond: 19.5);

        harness.Advance(TimeSpan.FromMinutes(20));
        await harness.RejectedFixAsync();

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.StationarySeconds);
        Assert.Null(view.StationarySinceUtc);
    }

    // ---- Stale cards ----

    [Fact]
    public async Task A_stale_card_keeps_its_arrival_when_the_last_fix_said_stopped()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(11_200, speedMetersPerSecond: 0.43);
        harness.Advance(harness.Options.StaleAfter + TimeSpan.FromHours(1));

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsStale);
        Assert.NotNull(view.StationarySinceUtc);
    }

    [Fact]
    public async Task A_stale_card_has_no_arrival_when_the_last_fix_said_moving()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(11_200, speedMetersPerSecond: 15);
        harness.Advance(harness.Options.StaleAfter + TimeSpan.FromHours(1));

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsStale);
        Assert.Null(view.StationarySinceUtc);
    }

    // ---- Staleness is about contact, not movement ----

    [Fact]
    public async Task Check_ins_keep_a_parked_phone_from_reading_as_lost()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);

        // Longer than the stale window in total, but never that long without contact.
        for (int checkIn = 0; checkIn < 6; checkIn++)
        {
            harness.Advance(TimeSpan.FromMinutes(20));
            await harness.CheckInAsync();
        }

        PresenceView view = await harness.ViewAsync();

        Assert.False(view.IsStale);
        Assert.Equal(TimeSpan.FromHours(2).TotalSeconds, view.StationarySeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task Silence_alone_makes_a_card_stale()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(harness.Options.StaleAfter + TimeSpan.FromMinutes(1));

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsStale);
    }

    // ---- The stop clock ----

    [Fact]
    public async Task A_fix_too_vague_to_resolve_the_threshold_does_not_restart_the_stop_clock()
    {
        // A phone sitting indoors at work drifted across a 143 m band on fixes accurate to 100 m.
        // One of them read far enough from the anchor to restart the clock, throwing away two hours
        // and eleven minutes of genuine dwell and reporting the owner as newly arrived.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(32_700, speedMetersPerSecond: 0, accuracyMeters: 12);
        harness.Advance(TimeSpan.FromHours(2));

        // 250 m from the anchor, which clears the 200 m threshold, on a fix that cannot resolve it.
        await harness.FixAsync(32_950, speedMetersPerSecond: 0.43, accuracyMeters: 100);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(TimeSpan.FromHours(2).TotalSeconds, view.StationarySeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task Relocating_restarts_the_stop_clock_but_moving_on_the_spot_does_not()
    {
        // A phone lying still indoors reported 2 m/s and discarded a clock that had legitimately
        // been running for forty minutes.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(50, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(40));
        await harness.FixAsync(60, speedMetersPerSecond: 2, accuracyMeters: 5);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(TimeSpan.FromMinutes(40).TotalSeconds, view.StationarySeconds!.Value, precision: 0);

        harness.Advance(TimeSpan.FromMinutes(5));
        await harness.FixAsync(3_000, speedMetersPerSecond: 0, accuracyMeters: 5);
        harness.Advance(harness.Options.DwellDebounce + TimeSpan.FromMinutes(1));

        PresenceView relocated = await harness.ViewAsync();

        Assert.Equal(
            (harness.Options.DwellDebounce + TimeSpan.FromMinutes(1)).TotalSeconds,
            relocated.StationarySeconds!.Value,
            precision: 0);
    }

    // ---- Carrying a drive-home estimate through an unrouteable fix ----
    // A phone parked 68 m from an unnamed service road produced fixes whose scatter crossed the snap
    // limit, so the "36 min away" line flickered off and on. While it has not left the spot, the last
    // estimate taken there is still true, so it is carried and marked.

    [Fact]
    public async Task A_parked_fix_that_cannot_be_routed_keeps_the_estimate_from_one_that_could()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        // Parked 30 km out. The first fix sets the anchor, and stands in for one OSRM could route.
        await harness.FixAsync(30_000, speedMetersPerSecond: 0);
        await harness.RouteLastFixAsync(travelSeconds: 2160, travelMeters: 34_000);
        harness.Advance(harness.Options.DwellDebounce + TimeSpan.FromMinutes(1));
        // Same spot, but this fix snapped too far from a road to route.
        await harness.FixAsync(30_030, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(2160, view.TravelSeconds);
        Assert.True(view.TravelEstimateHeld);
    }

    [Fact]
    public async Task An_estimate_is_not_carried_once_the_stop_it_belonged_to_is_left()
    {
        // The assumption the carry rests on: the estimate is only valid while they are in the spot it
        // was taken at. Distance from home is a radius, so the guard is the anchor, not the distance.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(30_000, speedMetersPerSecond: 0);
        await harness.RouteLastFixAsync(travelSeconds: 2160, travelMeters: 34_000);
        harness.Advance(TimeSpan.FromMinutes(3));
        // Moved five km. The relocation resets the anchor, so the earlier estimate no longer applies.
        await harness.FixAsync(35_000, speedMetersPerSecond: 20);

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.TravelSeconds);
        Assert.False(view.TravelEstimateHeld);
    }

    [Fact]
    public async Task A_carried_estimate_is_dropped_once_it_is_older_than_the_stale_window()
    {
        // The second bound: a held estimate must not outlive the card's own claim to be current.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(30_000, speedMetersPerSecond: 0);
        await harness.RouteLastFixAsync(travelSeconds: 2160, travelMeters: 34_000);
        harness.Advance(harness.Options.StaleAfter + TimeSpan.FromMinutes(5));
        await harness.FixAsync(30_030, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.TravelSeconds);
        Assert.False(view.TravelEstimateHeld);
    }

    [Fact]
    public async Task No_estimate_is_carried_onto_someone_who_is_home()
    {
        // Routing is skipped at home, so a home fix always lacks a route. Without the home guard a
        // just-cleared away estimate would print a drive time on someone sitting in the house.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(30_000, speedMetersPerSecond: 15);
        await harness.RouteLastFixAsync(travelSeconds: 2160, travelMeters: 34_000);
        harness.Advance(TimeSpan.FromMinutes(3));
        await harness.FixAsync(50, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(PresenceState.Home, view.State);
        Assert.Null(view.TravelSeconds);
        Assert.False(view.TravelEstimateHeld);
    }

    // ---- Time since crossing the home radius ----

    [Fact]
    public async Task Time_out_runs_from_leaving_home_through_stops_and_the_outer_ring()
    {
        // The question it answers is "when did they leave", which a stop on the way resets for dwell
        // and which crossing from near home to away does not change.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(1));
        await harness.FixAsync(500, speedMetersPerSecond: 12);
        DateTimeOffset left = harness.Clock.GetUtcNow();

        harness.Advance(TimeSpan.FromMinutes(10));
        await harness.FixAsync(harness.Options.NearbyRadiusMeters + 2_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(40));
        await harness.FixAsync(harness.Options.NearbyRadiusMeters - 500, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(10));

        PresenceView view = await harness.ViewAsync();

        Assert.NotEqual(PresenceState.Home, view.State);
        Assert.Equal(left, view.CrossedHomeUtc);
        Assert.Equal(TimeSpan.FromHours(1).TotalSeconds, view.SinceCrossedHomeSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task Time_home_survives_a_walking_pace_reading_in_the_house()
    {
        // Walking across an apartment building put "On the move" on a card that had been home all
        // evening, and the duration vanished with it. The arrival has not changed, so neither should
        // the time since it.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(3_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(5));
        await harness.FixAsync(40, speedMetersPerSecond: 0);
        DateTimeOffset arrived = harness.Clock.GetUtcNow();

        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixAsync(60, speedMetersPerSecond: 4, accuracyMeters: 3);

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsMoving);
        Assert.Null(view.StationarySeconds);
        Assert.Equal(PresenceState.Home, view.State);
        Assert.Equal(arrived, view.CrossedHomeUtc);
    }

    [Fact]
    public async Task Time_home_is_withheld_once_a_moving_fix_at_home_goes_unanswered()
    {
        // How a departure looks from here: one fix as they set off, still inside the radius, then an
        // iPhone holds the drive until later. After the movement claim expires, "home for three
        // hours" would be claiming they stayed.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(3_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(5));
        await harness.FixAsync(40, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixAsync(120, speedMetersPerSecond: 8, accuracyMeters: 3);
        harness.Advance(harness.Options.MovingClaimLifetime + TimeSpan.FromMinutes(1));

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(PresenceState.Home, view.State);
        Assert.False(view.IsMoving);
        Assert.Null(view.CrossedHomeUtc);
        Assert.Null(view.SinceCrossedHomeSeconds);
        Assert.Null(view.StationarySeconds);
    }

    [Fact]
    public async Task Time_home_returns_once_a_check_in_says_the_phone_stopped()
    {
        // The same unanswered moving fix, then the client's stop detection checks in: they were
        // pacing the house, not leaving, and the arrival time stands.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(3_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(5));
        await harness.FixAsync(40, speedMetersPerSecond: 0);
        DateTimeOffset arrived = harness.Clock.GetUtcNow();
        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixAsync(120, speedMetersPerSecond: 8, accuracyMeters: 3);
        harness.Advance(harness.Options.MovingClaimLifetime + TimeSpan.FromMinutes(1));
        await harness.CheckInAsync();

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(arrived, view.CrossedHomeUtc);
    }

    [Fact]
    public async Task A_buffered_departure_is_dated_when_it_happened()
    {
        // An iPhone recorded every fix of a departure but uploaded none of them for half an hour,
        // then sent the lot in 25 seconds. "Out 30 min" is the truth; "out under a minute" is not.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(31));
        await harness.FixAsync(400, speedMetersPerSecond: 10, recordedAgo: TimeSpan.FromMinutes(30));

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(harness.Clock.GetUtcNow() - TimeSpan.FromMinutes(30), view.CrossedHomeUtc);
    }

    [Fact]
    public async Task A_phone_clock_running_ahead_cannot_date_a_crossing_into_the_future()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(10));
        await harness.FixAsync(400, speedMetersPerSecond: 10, recordedAgo: TimeSpan.FromSeconds(-19));

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(harness.Clock.GetUtcNow(), view.CrossedHomeUtc);
        Assert.Equal(0, view.SinceCrossedHomeSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_first_report_claims_no_crossing()
    {
        // It says which side of the line someone is on, but not when they got there.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.CrossedHomeUtc);
        Assert.Null(view.SinceCrossedHomeSeconds);
    }

    // ---- Buffered uploads ----

    [Fact]
    public async Task A_stop_made_during_a_buffered_upload_is_dated_when_it_began()
    {
        // The server was unreachable for twenty minutes and an iPhone held 139 fixes, then sent them
        // in 19 seconds. Its stop clock started at the upload, four minutes after its last movement.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixAsync(7_000, speedMetersPerSecond: 15, recordedAgo: TimeSpan.FromMinutes(25));
        harness.Advance(TimeSpan.FromSeconds(1));
        await harness.FixAsync(8_000, speedMetersPerSecond: 0, recordedAgo: TimeSpan.FromMinutes(20));

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(harness.Clock.GetUtcNow() - TimeSpan.FromMinutes(20), view.StationarySinceUtc);
    }

    [Fact]
    public async Task A_repeated_fix_is_contact_and_not_a_stop()
    {
        // The client resends a fix it could not confirm, with the same timestamp. Both iPhones do it,
        // a hundred or so times a month each, mostly while driving in patchy signal.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromSeconds(8));
        await harness.FixAsync(20_000, speedMetersPerSecond: 15, recordedAgo: TimeSpan.FromSeconds(8));

        PresenceView view = await harness.ViewAsync();

        Assert.True(view.IsMoving);
        Assert.Equal(harness.Clock.GetUtcNow(), view.LastSeenUtc);
    }

    [Fact]
    public async Task A_phone_clock_running_ahead_cannot_date_a_stop_into_the_future()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 0, recordedAgo: TimeSpan.FromSeconds(-19));
        harness.Advance(harness.Options.DwellDebounce);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(harness.Clock.GetUtcNow() - harness.Options.DwellDebounce, view.StationarySinceUtc);
    }

    [Fact]
    public async Task A_buffered_moving_fix_is_believed_from_when_it_was_taken()
    {
        // The last fix of a held drive arrives minutes after it was taken. Timing the claim from the
        // upload would keep "On the move" on the card for those minutes after they had stopped.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 15, recordedAgo: TimeSpan.FromMinutes(4));
        Assert.True((await harness.ViewAsync()).IsMoving);

        harness.Advance(harness.Options.MovingClaimLifetime - TimeSpan.FromMinutes(3));

        Assert.False((await harness.ViewAsync()).IsMoving);
    }

    [Fact]
    public async Task A_buffered_fix_from_the_previous_spot_does_not_lend_it_a_drive_time()
    {
        // The stop anchor is dated by the phone, so a fix from the previous spot, uploaded in the
        // same backlog, arrives after the anchor's time even though it was taken before it.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(5_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixAsync(5_000, speedMetersPerSecond: 0, recordedAgo: TimeSpan.FromMinutes(25));
        await harness.RouteLastFixAsync(travelSeconds: 600, travelMeters: 6_000);
        harness.Advance(TimeSpan.FromSeconds(1));
        await harness.FixAsync(9_000, speedMetersPerSecond: 0, recordedAgo: TimeSpan.FromMinutes(10));

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.TravelSeconds);
        Assert.False(view.TravelEstimateHeld);
    }

    // ---- Coming back ----

    [Fact]
    public async Task Coming_back_to_a_long_stop_resumes_its_clock()
    {
        // Replayed from 2026-12-08: at one site from 8:30, a 16-minute trip to another site 622 m
        // away at 2:31, then back. The card went from six hours to "under a minute".
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        DateTimeOffset arrived = harness.Clock.GetUtcNow();
        harness.Advance(TimeSpan.FromHours(6));
        await harness.FixAsync(20_622, speedMetersPerSecond: 8);
        harness.Advance(TimeSpan.FromMinutes(8));
        await harness.FixAsync(20_622, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(8));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(arrived, view.StationarySinceUtc);
        Assert.Single(harness.Log.Lines, line => line.StartsWith("Resumed Test's stop from ") && line.EndsWith(" after 16 min away."));
    }

    [Fact]
    public async Task Coming_back_to_a_short_stop_starts_a_new_one()
    {
        // Twenty minutes at a shop is not somewhere anyone has settled.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(20));
        await harness.FixAsync(20_622, speedMetersPerSecond: 8);
        harness.Advance(TimeSpan.FromMinutes(10));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        DateTimeOffset back = harness.Clock.GetUtcNow();
        harness.Advance(harness.Options.DwellDebounce);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(back, view.StationarySinceUtc);
    }

    [Fact]
    public async Task Coming_back_after_a_long_absence_starts_a_new_stop()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixAsync(25_000, speedMetersPerSecond: 15);
        harness.Advance(harness.Options.ResumeWithin + TimeSpan.FromMinutes(1));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        DateTimeOffset back = harness.Clock.GetUtcNow();
        harness.Advance(harness.Options.DwellDebounce);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(back, view.StationarySinceUtc);
    }

    [Fact]
    public async Task Settling_somewhere_new_nearby_still_starts_a_new_stop()
    {
        // The next shop over is a different place, whoever was where before.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixAsync(20_400, speedMetersPerSecond: 0);
        DateTimeOffset moved = harness.Clock.GetUtcNow();
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixAsync(20_400, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(moved, view.StationarySinceUtc);
    }

    [Fact]
    public async Task Coming_back_does_not_borrow_a_drive_time_from_the_trip()
    {
        // The clock resumes from the morning, but the estimate routed at the other site was a drive
        // from there, not from here.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixAsync(20_622, speedMetersPerSecond: 0);
        await harness.RouteLastFixAsync(travelSeconds: 300, travelMeters: 3_000);
        harness.Advance(TimeSpan.FromMinutes(15));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        PresenceView view = await harness.ViewAsync();

        Assert.Null(view.TravelSeconds);
        Assert.False(view.TravelEstimateHeld);
    }

    [Fact]
    public async Task Coming_home_does_not_resume_the_last_time_at_home()
    {
        // A phone coming home often reports first from just outside the radius. That fix must not
        // pick up the days-old clock from the last time they were here.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(0, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(20));
        await harness.FixAsync(5_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromMinutes(40));
        await harness.FixAsync(harness.Options.HomeRadiusMeters + 20, speedMetersPerSecond: 0);
        DateTimeOffset back = harness.Clock.GetUtcNow();
        harness.Advance(harness.Options.DwellDebounce);

        PresenceView view = await harness.ViewAsync();

        Assert.Equal(back, view.StationarySinceUtc);
    }
}
