namespace WhosHome.Server.Data;

/// <summary>
/// A member of the household. <see cref="DeviceId"/> doubles as the ingest credential,
/// so it must be long and random rather than a name.
/// </summary>
public class Person
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public required string DeviceId { get; set; }

    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Where this person sits on the board and in the admin list. Seeded from the order
    /// people were added, and rewritten wholesale when the admin drags a row, so it is a position
    /// rather than a rank: the values only mean anything relative to each other.</summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// The most recent raw fix, overwritten on every report. This is the only place raw
    /// coordinates exist, so the database cannot accumulate a location history no matter how
    /// long it runs. Kept because routing needs an origin to compute travel time from.
    /// </summary>
    public double? LastLatitude { get; set; }

    public double? LastLongitude { get; set; }

    /// <summary>Short-lived code this person types into the web app to start a session.
    /// Cleared as soon as it is used.</summary>
    public string? LoginCode { get; set; }

    public DateTimeOffset? LoginCodeExpiresUtc { get; set; }

    /// <summary>Unguessable token for this person's setup page. The page is unauthenticated by
    /// necessity, since the whole point is that they can open it before they have a session, so
    /// the token is long and expires alongside the code it reveals.</summary>
    public string? SetupToken { get; set; }

    public DateTimeOffset? SetupTokenExpiresUtc { get; set; }

    /// <summary>The state at the previous report, kept so arrivals can be detected as a change
    /// rather than re-notified on every report while someone sits at home.</summary>
    public Presence.PresenceState LastState { get; set; } = Presence.PresenceState.Unknown;

    /// <summary>
    /// The last time the device made contact at all, whether that was a position or a heartbeat.
    /// This drives the age shown on the board and whether someone reads as stale, because with
    /// stop detection enabled a phone that has not moved sends nothing for hours quite normally.
    /// </summary>
    public DateTimeOffset? LastSeenUtc { get; set; }

    /// <summary>
    /// The last time the device checked in without a position, which is a stronger statement than
    /// <see cref="LastSeenUtc"/>. The client only sends these while its own stop detection says it
    /// has stopped, so one arriving after the last fix is the device telling us it has parked.
    /// <para>
    /// Tracked separately because a fix rejected for poor accuracy is also recorded as contact and
    /// also moves <see cref="LastSeenUtc"/>, while saying nothing at all about whether anyone
    /// stopped. Reading that as a stop would manufacture exactly the false claim the rest of this
    /// works to avoid.
    /// </para>
    /// </summary>
    public DateTimeOffset? LastCheckInUtc { get; set; }

    /// <summary>When this person last settled in one spot, measuring the current stop rather than
    /// the time since they were last seen.</summary>
    public DateTimeOffset? StationarySinceUtc { get; set; }

    /// <summary>
    /// When they last crossed the home radius, in either direction: their arrival while they are
    /// home, their departure while they are out. Unlike <see cref="StationarySinceUtc"/> it is
    /// untouched by anything that happens on one side of the line, so a stop on the way, a walking
    /// pace reading in the house, or a drive back and forth across the outer ring leaves it alone.
    /// Null until the first crossing we see, since a first-ever report says where someone is but
    /// not when they got there.
    /// </summary>
    public DateTimeOffset? CrossedHomeUtc { get; set; }

    /// <summary>
    /// The spot <see cref="StationarySinceUtc"/> refers to. The clock resets when a fix lands
    /// further than the movement threshold from here, which is the only way to notice a journey made
    /// of steps that are individually too small to count: a car reporting every few seconds moves
    /// under a hundred metres per fix and can cross a county without any single pair of fixes
    /// looking like movement.
    /// </summary>
    public double? StationaryLatitude { get; set; }

    public double? StationaryLongitude { get; set; }

    /// <summary>When the current anchor was set. The same as <see cref="StationarySinceUtc"/> except
    /// after someone comes back to a stop, when the clock resumes from the stop's original start but
    /// everything measured at this spot, like a held drive estimate, must still begin at the return.
    /// Null on rows written before it existed, which then fall back to the stop's start.</summary>
    public DateTimeOffset? StationaryAnchoredUtc { get; set; }

    /// <summary>
    /// The last stop that lasted <see cref="Configuration.WhosHomeOptions.ResumableStop"/> or longer
    /// and that they then left, kept so coming back to it within
    /// <see cref="Configuration.WhosHomeOptions.ResumeWithin"/> picks its clock up again. Overwritten
    /// by the next such stop, like the anchor, so it never becomes a history.
    /// </summary>
    public double? PreviousStopLatitude { get; set; }

    public double? PreviousStopLongitude { get; set; }

    /// <summary>When the stop in <see cref="PreviousStopLatitude"/> began.</summary>
    public DateTimeOffset? PreviousStopSinceUtc { get; set; }

    /// <summary>When they left the stop in <see cref="PreviousStopLatitude"/>.</summary>
    public DateTimeOffset? PreviousStopLeftUtc { get; set; }

    /// <summary>When the previous position arrived, as opposed to the previous contact of any kind.
    /// Needed to turn a distance between two fixes into a speed for devices that report none.</summary>
    public DateTimeOffset? LastFixUtc { get; set; }

    /// <summary>When this person last had the board open, for the admin page. Recorded from their
    /// own session only, at most every few minutes, and only while the page is on screen. See
    /// <see cref="Presence.BoardOpens"/>.</summary>
    public DateTimeOffset? LastOpenedUtc { get; set; }

    /// <summary>How many separate days, in the server's time zone, this person has had the board
    /// open since tracking began. A count rather than a log, so nothing accumulates.</summary>
    public int DaysOpened { get; set; }

    public List<PositionReport> Reports { get; set; } = [];

    public List<DeviceSubscription> Subscriptions { get; set; } = [];
}
