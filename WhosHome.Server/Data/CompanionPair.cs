namespace WhosHome.Server.Data;

/// <summary>
/// What the board last concluded about two people being out together, kept so a restart or an
/// update does not start everyone's "together" time over. Rows exist only for pairs that are
/// together or recently parted; anyone home or gone quiet has no row. The lower person id is always
/// <see cref="FirstPersonId"/>, so each pair has exactly one row.
/// </summary>
public class CompanionPair
{
    public int Id { get; set; }

    public int FirstPersonId { get; set; }

    public Person? First { get; set; }

    public int SecondPersonId { get; set; }

    public Person? Second { get; set; }

    /// <summary>When their current time together began. Null once they have parted.</summary>
    public DateTimeOffset? TogetherSinceUtc { get; set; }

    /// <summary>When they last parted, for the grace period that lets a brief split, often one bad
    /// fix, keep the time together they had.</summary>
    public DateTimeOffset? PartedUtc { get; set; }

    /// <summary>When the time together they parted from began, restored if they meet again within
    /// the grace period.</summary>
    public DateTimeOffset? PartedFromSinceUtc { get; set; }
}
