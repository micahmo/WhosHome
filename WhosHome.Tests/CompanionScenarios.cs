using WhosHome.Server.Data;
using WhosHome.Server.Presence;

namespace WhosHome.Tests;

/// <summary>
/// Who is out together. Compared from where each phone actually is, never from distance from home:
/// two people the same distance out can be on opposite sides of town, and the first version of this
/// idea, written elsewhere, announced exactly that as "together".
/// </summary>
public class CompanionScenarios
{
    [Fact]
    public async Task Two_people_stopped_at_the_same_place_are_together()
    {
        // The phones' last fixes can be minutes apart; once both have stopped, that does not matter.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(8));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);
        PresenceView theirs = await harness.ViewOfAsync(sevano);

        Assert.Equal(["Sevano"], mine.TogetherWith);
        Assert.Equal(["Test"], theirs.TogetherWith);
        Assert.Equal(0, mine.TogetherGroup);
        Assert.Equal(0, theirs.TogetherGroup);
    }

    [Fact]
    public async Task The_same_distance_out_in_opposite_directions_is_not_together()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, -20_000, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(mine.DistanceMeters!.Value, (await harness.ViewOfAsync(sevano)).DistanceMeters!.Value, precision: 0);
        Assert.Empty(mine.TogetherWith);
        Assert.Null(mine.TogetherGroup);
    }

    [Fact]
    public async Task A_shared_drive_at_highway_speed_is_together()
    {
        // Two phones in one car, fixes 20 seconds apart at 30 m/s: 600 m apart on paper, which only
        // the allowance for motion between the fixes reads correctly.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 30);
        harness.Advance(TimeSpan.FromSeconds(20));
        await harness.FixForAsync(sevano, 20_600, speedMetersPerSecond: 30);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.True(mine.IsMoving);
        Assert.Equal(["Sevano"], mine.TogetherWith);
    }

    [Fact]
    public async Task Moving_fixes_minutes_apart_claim_nothing()
    {
        // Three minutes at 30 m/s is over five kilometres, so the same spot three minutes apart says
        // nothing about whether they were in the same car.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 30);
        harness.Advance(TimeSpan.FromMinutes(3));
        await harness.FixForAsync(sevano, 20_000, speedMetersPerSecond: 30);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Empty(mine.TogetherWith);
    }

    [Fact]
    public async Task A_shared_drive_stays_together_while_one_phone_goes_quiet()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 30);
        harness.Advance(TimeSpan.FromSeconds(5));
        await harness.FixForAsync(sevano, 20_150, speedMetersPerSecond: 30);
        Assert.Equal(["Sevano"], (await harness.ViewOfAsync(harness.Person)).TogetherWith);

        // Sevano's phone holds its fixes; this one keeps reporting. The two can no longer be
        // compared, which is not evidence they parted.
        harness.Advance(TimeSpan.FromMinutes(2));
        await harness.FixAsync(23_600, speedMetersPerSecond: 30);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(["Sevano"], mine.TogetherWith);
    }

    [Fact]
    public async Task Driving_away_from_someone_who_stayed_ends_it()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_000, speedMetersPerSecond: 0);
        Assert.Equal(["Sevano"], (await harness.ViewOfAsync(harness.Person)).TogetherWith);

        // Sevano is still where he stopped, so a moving fix taken since compares against it.
        harness.Advance(TimeSpan.FromMinutes(5));
        await harness.FixAsync(21_000, speedMetersPerSecond: 15);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Empty(mine.TogetherWith);
    }

    [Fact]
    public async Task Nobody_is_together_at_home()
    {
        // The card already says they are both home.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 30, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(PresenceState.Home, mine.State);
        Assert.Empty(mine.TogetherWith);
    }

    [Fact]
    public async Task A_stale_card_leaves_its_group()
    {
        // A phone that stopped checking in has a last fix that no longer says where anyone is.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_000, speedMetersPerSecond: 0);
        harness.Advance(harness.Options.StaleAfter + TimeSpan.FromMinutes(1));
        await harness.FixForAsync(sevano, 20_000, speedMetersPerSecond: 0);

        PresenceView theirs = await harness.ViewOfAsync(sevano);

        Assert.True((await harness.ViewOfAsync(harness.Person)).IsStale);
        Assert.Empty(theirs.TogetherWith);
    }

    [Fact]
    public async Task Groups_are_numbered_in_board_order()
    {
        // The number picks the color, so it follows the first card in each group rather than
        // whichever pair happened to be compared first.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person alaina = await harness.AddPersonAsync("Alaina");
        Person sevano = await harness.AddPersonAsync("Sevano");
        Person rosa = await harness.AddPersonAsync("Rosa");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(alaina, -20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(rosa, -20_000, speedMetersPerSecond: 0);

        Assert.Equal(0, (await harness.ViewOfAsync(harness.Person)).TogetherGroup);
        Assert.Equal(1, (await harness.ViewOfAsync(alaina)).TogetherGroup);
        Assert.Equal(0, (await harness.ViewOfAsync(sevano)).TogetherGroup);
        Assert.Equal(1, (await harness.ViewOfAsync(rosa)).TogetherGroup);
        Assert.Equal(["Rosa"], (await harness.ViewOfAsync(alaina)).TogetherWith);
    }

    [Fact]
    public async Task A_repeated_fix_does_not_split_a_shared_drive()
    {
        // Replayed from a drive on 2026-12-03. One phone uploaded a fix a second time, 13 seconds
        // after taking it, by which point the other phone's newest fix was 180 m further on. The
        // repeat had moved 0 m from itself, read as stopped, and split them for ten seconds.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromSeconds(6));
        await harness.FixForAsync(sevano, 20_090, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromSeconds(6));
        await harness.FixForAsync(sevano, 20_180, speedMetersPerSecond: 15);
        harness.Advance(TimeSpan.FromSeconds(1));
        await harness.FixAsync(20_000, speedMetersPerSecond: 15, recordedAgo: TimeSpan.FromSeconds(13));

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.True(mine.IsMoving);
        Assert.Equal(["Sevano"], mine.TogetherWith);
    }

    // ---- How long ----

    [Fact]
    public async Task Time_together_at_a_stop_counts_from_the_later_arrival()
    {
        // Already at work for hours when Sevano arrives: together since he got there, not since the
        // morning.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(3));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(24));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);
        PresenceView theirs = await harness.ViewOfAsync(sevano);

        Assert.Equal(TimeSpan.FromMinutes(24).TotalSeconds, mine.TogetherSeconds!.Value, precision: 0);
        Assert.Equal(TimeSpan.FromMinutes(24).TotalSeconds, theirs.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_shared_drive_that_ends_at_a_shared_stop_counts_from_the_drive()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(5_000, speedMetersPerSecond: 25);
        await harness.FixForAsync(sevano, 5_050, speedMetersPerSecond: 25);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromMinutes(15));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(TimeSpan.FromMinutes(45).TotalSeconds, mine.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task Parting_and_meeting_again_starts_the_time_over()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromHours(1));
        await harness.FixForAsync(sevano, 30_000, speedMetersPerSecond: 0);
        Assert.Empty((await harness.ViewOfAsync(harness.Person)).TogetherWith);
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        harness.Advance(TimeSpan.FromMinutes(10));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(TimeSpan.FromMinutes(10).TotalSeconds, mine.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_brief_split_keeps_the_time_together()
    {
        // The 3:07 PM case: one bad fix puts Sevano 10 km off for a few seconds. That is not two
        // people parting, so their hour together should survive it.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromHours(1));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 30_000, speedMetersPerSecond: 0);
        Assert.Empty((await harness.ViewOfAsync(harness.Person)).TogetherWith);
        harness.Advance(TimeSpan.FromSeconds(8));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(["Sevano"], mine.TogetherWith);
        Assert.Equal(TimeSpan.FromSeconds(3608).TotalSeconds, mine.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_split_longer_than_the_grace_starts_the_time_over()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromHours(1));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 30_000, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(harness.Options.TogetherGrace + TimeSpan.FromMinutes(1));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(["Sevano"], mine.TogetherWith);
        Assert.Equal(0, mine.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_restart_keeps_the_time_together()
    {
        // A shared drive then a shared stop counts from the drive. After a restart, nothing in the
        // fixes says when the drive began, so only the saved pair can keep it.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(5_000, speedMetersPerSecond: 25);
        await harness.FixForAsync(sevano, 5_050, speedMetersPerSecond: 25);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromMinutes(15));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromMinutes(30));

        harness.Restart();
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(TimeSpan.FromMinutes(45).TotalSeconds, mine.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task A_restart_during_a_brief_split_still_forgives_it()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromHours(1));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 30_000, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);

        harness.Restart();
        harness.Advance(TimeSpan.FromMinutes(2));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);

        PresenceView mine = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(TimeSpan.FromMinutes(62).TotalSeconds, mine.TogetherSeconds!.Value, precision: 0);
    }

    [Fact]
    public async Task Getting_home_forgets_the_saved_pair()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        Assert.Equal(1, await harness.SavedPairCountAsync());

        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixAsync(0, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);

        Assert.Equal(0, await harness.SavedPairCountAsync());
    }

    [Fact]
    public async Task Nobody_out_alone_has_a_time_together()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);

        Assert.Null((await harness.ViewOfAsync(harness.Person)).TogetherSeconds);
    }

    // ---- The log ----

    [Fact]
    public async Task Coming_together_and_parting_are_logged_once_each()
    {
        // The log is the record of when people were together; the board keeps none.
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixForAsync(sevano, 30_000, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        await harness.FixAsync(0, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);

        string[] lines = [.. harness.Log.Lines.Where(line => line.Contains("Sevano"))];

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Test and Sevano are together, 20 m apart", lines[0]);
        Assert.Matches(@"^Test and Sevano are apart: \d+ m between fixes \d+ s apart, stopped and stopped\.$", lines[1]);
    }

    [Fact]
    public async Task A_forgiven_split_is_logged_as_together_again()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromHours(1));
        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 30_000, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromSeconds(8));
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);

        // Sevano coming back also resumes his stop, which is its own line.
        string[] lines = [.. harness.Log.Lines.Where(line => line.StartsWith("Test and Sevano"))];

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Test and Sevano are apart:", lines[1]);
        Assert.StartsWith("Test and Sevano are together again after 8 s apart, 20 m apart; still together since ", lines[2]);
    }

    [Fact]
    public async Task Getting_home_ends_a_together_in_the_log()
    {
        await using PresenceHarness harness = await PresenceHarness.StartAsync();
        Person sevano = await harness.AddPersonAsync("Sevano");

        await harness.FixAsync(20_000, speedMetersPerSecond: 0);
        await harness.FixForAsync(sevano, 20_020, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);
        harness.Advance(TimeSpan.FromMinutes(30));
        await harness.FixAsync(0, speedMetersPerSecond: 0);
        _ = await harness.ViewOfAsync(harness.Person);

        Assert.Contains("Test and Sevano are no longer together: Test got home.", harness.Log.Lines);
    }
}
