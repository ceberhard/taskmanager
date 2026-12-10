using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskOrganizer.Web.Integrations;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Services;

namespace TaskOrganizer.Tests;

/// <summary>A clock the test moves by hand, in a chosen time zone.</summary>
public sealed class FakeTimeProvider : TimeProvider
{
    private readonly TimeZoneInfo _zone;
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTime localNow, TimeZoneInfo? zone = null)
    {
        _zone = zone ?? TimeZoneInfo.Utc;
        SetLocal(localNow);
    }

    public override TimeZoneInfo LocalTimeZone => _zone;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void SetLocal(DateTime localNow)
    {
        DateTime unspecified = DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified);
        _utcNow = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(unspecified, _zone), TimeSpan.Zero);
    }

    public void Advance(TimeSpan by) => _utcNow = _utcNow.Add(by);
}

/// <summary>
/// A real SQLite database held in memory and built by the same migrations the app runs,
/// so the tests also prove the migrations produce a working schema.
/// </summary>
public sealed class TestHost : IDisposable
{
    private readonly SqliteConnection _connection;

    public TestHost(DateTime localNow, TimeZoneInfo? zone = null)
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        Time = new FakeTimeProvider(localNow, zone);
        Db = NewContext();
        Db.Database.Migrate();

        Clock = new LocalClock(Time);
        Settings = new SettingsService(Db);
        Projects = new ProjectService(Db, Clock);
        Tasks = new TaskService(Db, Clock, Settings);
        TimeLog = new TimeLogService(Db, Clock, Settings);
        Importer = new PunchdownImporter(Db, Clock);
        TimeImporter = new TimeLogImporter(Db, TimeLog);
        Suggestions = new DaySuggestionService(Db, Clock, Settings, Tasks);
        HoldReasons = new HoldReasonService(Db);
        Reports = new WeeklyReportService(Db, Clock, TimeLog);

        // Integrations: fake servers and a throwaway credential folder, never the real ones.
        CredentialFolder = Path.Combine(Path.GetTempPath(), "taskorganizer-credentials-" + Guid.NewGuid().ToString("N"));
        Credentials = new CredentialStore(new EphemeralDataProtectionProvider(), Options.Create(new CredentialOptions { Folder = CredentialFolder }));
        Integrations = new IntegrationSettingsService(Db, Settings, Credentials);
        External = new ExternalTaskService(Db, Tasks, Clock);
        References = new ReferenceImportService(External, Integrations, Settings, new JiraClient(new HttpClient(JiraServer)), new AzureDevOpsClient(new HttpClient(AzureDevOpsServer)), Microsoft.Extensions.Logging.Abstractions.NullLogger<ReferenceImportService>.Instance);
    }

    public FakeTimeProvider Time { get; }
    public AppDbContext Db { get; }
    public LocalClock Clock { get; }
    public SettingsService Settings { get; }
    public ProjectService Projects { get; }
    public TaskService Tasks { get; }
    public TimeLogService TimeLog { get; }
    public PunchdownImporter Importer { get; }
    public TimeLogImporter TimeImporter { get; }
    public DaySuggestionService Suggestions { get; }
    public HoldReasonService HoldReasons { get; }
    public WeeklyReportService Reports { get; }
    public FakeHttpHandler JiraServer { get; } = new();
    public FakeHttpHandler AzureDevOpsServer { get; } = new();
    public string CredentialFolder { get; }
    public CredentialStore Credentials { get; }
    public IntegrationSettingsService Integrations { get; }
    public ExternalTaskService External { get; }
    public ReferenceImportService References { get; }

    /// <summary>Sets up both integrations as a person would in Settings, against the fake servers.</summary>
    public async Task ConnectIntegrationsAsync()
    {
        await Integrations.SaveJiraAsync("https://example.atlassian.net", "someone@example.com", "fake-jira-token");
        await Integrations.SaveAzureDevOpsAsync("https://dev.azure.com/example-org", null, "fake-ado-token");
    }

    /// <summary>A second context on the same database, to read what was actually saved.</summary>
    public AppDbContext NewContext()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        return new AppDbContext(options);
    }

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
        if (Directory.Exists(CredentialFolder))
        {
            Directory.Delete(CredentialFolder, recursive: true);
        }
    }
}
