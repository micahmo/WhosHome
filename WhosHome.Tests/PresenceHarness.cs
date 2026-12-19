using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WhosHome.Server.Configuration;
using WhosHome.Server.Data;
using WhosHome.Server.Presence;
using WhosHome.Server.Routing;

namespace WhosHome.Tests;

/// <summary>
/// One person, one real SQLite database, and a clock the test drives. Real SQLite rather than the
/// in-memory provider because the timestamps go through a value converter, and a test that skipped
/// it would not be exercising the thing that runs.
///
/// Positions are given in metres north of home so the scenarios read as journeys rather than as
/// coordinates. Speeds are metres per second, matching what is stored; the knots conversion belongs
/// to the ingest parser and is not what these tests are about.
/// </summary>
internal sealed class PresenceHarness : IAsyncDisposable
{
    private const double HomeLatitude = 40.000000;
    private const double HomeLongitude = -100.000000;
    private const double MetresPerDegreeLatitude = 111_320;

    private readonly SqliteConnection _connection;
    private readonly WhosHomeContext _context;
    private readonly Func<PresenceService> _createService;

    private PresenceHarness(
        SqliteConnection connection,
        WhosHomeContext context,
        Func<PresenceService> createService,
        FakeTimeProvider clock,
        Person person,
        WhosHomeOptions options,
        ListLogger<PresenceService> log)
    {
        Log = log;
        _connection = connection;
        _context = context;
        _createService = createService;
        Service = createService();
        Clock = clock;
        Person = person;
        Options = options;
    }

    public PresenceService Service { get; private set; }

    /// <summary>A server restart: a fresh service with empty memory over the same database, as
    /// after an update or a reboot.</summary>
    public void Restart() => Service = _createService();

    /// <summary>How many pairs the database is keeping.</summary>
    public Task<int> SavedPairCountAsync() => _context.CompanionPairs.CountAsync();

    public FakeTimeProvider Clock { get; }

    public Person Person { get; }

    public WhosHomeOptions Options { get; }

    /// <summary>What the service logged, for scenarios about the log itself.</summary>
    public ListLogger<PresenceService> Log { get; }

    public static async Task<PresenceHarness> StartAsync(Action<WhosHomeOptions>? configure = null)
    {
        SqliteConnection connection = new("Filename=:memory:");
        await connection.OpenAsync();

        DbContextOptions<WhosHomeContext> contextOptions = new DbContextOptionsBuilder<WhosHomeContext>()
            .UseSqlite(connection)
            .Options;

        WhosHomeContext context = new(contextOptions);
        await context.Database.EnsureCreatedAsync();

        WhosHomeOptions options = new()
        {
            HomeLatitude = HomeLatitude,
            HomeLongitude = HomeLongitude,
        };
        configure?.Invoke(options);

        // Fully qualified: this type has its own Options property, which otherwise wins.
        IOptions<WhosHomeOptions> wrapped = Microsoft.Extensions.Options.Options.Create(options);
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 8, 10, 9, 0, 0, TimeSpan.Zero));

        // Routing is off, so this never reaches the network. It is required only because the
        // service takes one.
        OsrmClient routing = new(
            new HttpClient(),
            new OsrmCircuit(wrapped, clock),
            wrapped,
            NullLogger<OsrmClient>.Instance);

        Person person = new()
        {
            Name = "Test",
            DeviceId = "device",
            CreatedUtc = clock.GetUtcNow(),
        };
        context.People.Add(person);
        await context.SaveChangesAsync();

        ListLogger<PresenceService> log = new();
        return new PresenceHarness(
            connection,
            context,
            () => new PresenceService(context, routing, wrapped, clock, new CompanionMemory(), log),
            clock,
            person,
            options,
            log);
    }

    /// <summary>A position report, given as a distance north of home in metres. <paramref
    /// name="recordedAgo"/> is how long before arrival the phone took it, as in a buffered upload;
    /// negative for a phone whose clock runs ahead.</summary>
    public Task FixAsync(
        double metresFromHome,
        double speedMetersPerSecond,
        double accuracyMeters = 5,
        TimeSpan recordedAgo = default)
    {
        return FixForAsync(Person, metresFromHome, speedMetersPerSecond, accuracyMeters, recordedAgo);
    }

    /// <summary>A second household member, for scenarios about more than one person. Added after
    /// the harness's own person, so they follow it in board order.</summary>
    public async Task<Person> AddPersonAsync(string name)
    {
        Person person = new()
        {
            Name = name,
            DeviceId = $"device-{name}",
            CreatedUtc = Clock.GetUtcNow(),
        };
        _context.People.Add(person);
        await _context.SaveChangesAsync();
        return person;
    }

    /// <summary><see cref="FixAsync"/> for any household member. Negative distances are south of
    /// home, so two people can be the same distance out in opposite directions.</summary>
    public Task FixForAsync(
        Person person,
        double metresFromHome,
        double speedMetersPerSecond,
        double accuracyMeters = 5,
        TimeSpan recordedAgo = default)
    {
        return Service.RecordAsync(
            person,
            HomeLatitude + (metresFromHome / MetresPerDegreeLatitude),
            HomeLongitude,
            Clock.GetUtcNow() - recordedAgo,
            accuracyMeters,
            batteryPercent: 80,
            speedMetersPerSecond,
            isCharging: false,
            CancellationToken.None);
    }

    /// <summary>What the client sends while its own stop detection says it has stopped.</summary>
    public Task CheckInAsync()
    {
        return Service.RecordCheckInAsync(Person, CancellationToken.None);
    }

    /// <summary>A fix rejected for poor accuracy. Contact, and nothing more.</summary>
    public Task RejectedFixAsync()
    {
        return Service.RecordContactAsync(Person, CancellationToken.None);
    }

    /// <summary>Stamps a drive-home estimate onto the most recent report, standing in for a fix OSRM
    /// routed. Routing is off in these tests, so every stored report otherwise has no travel time and
    /// the carry-forward would have nothing to carry.</summary>
    public async Task RouteLastFixAsync(double travelSeconds, double travelMeters)
    {
        PositionReport latest = await _context.Reports
            .OrderByDescending(report => report.ReceivedUtc)
            .FirstAsync();
        latest.TravelSeconds = travelSeconds;
        latest.TravelMeters = travelMeters;
        await _context.SaveChangesAsync();
    }

    public void Advance(TimeSpan amount)
    {
        Clock.Advance(amount);
    }

    public async Task<PresenceView> ViewOfAsync(Person person)
    {
        IReadOnlyList<PresenceView> views = await Service.GetPresenceAsync(CancellationToken.None);
        return views.Single(view => view.PersonId == person.Id);
    }

    public async Task<PresenceView> ViewAsync()
    {
        IReadOnlyList<PresenceView> views = await Service.GetPresenceAsync(CancellationToken.None);
        return views.Single();
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
