# CapFrameX.Service.Data

Data access layer for CapFrameX using Entity Framework Core and SQLite.

## Features

### Database Technology
- **SQLite** - Lightweight embedded database (~1MB)
- **Entity Framework Core 11** - Code-first migrations
- **No Installation Required** - Database runs locally in app folder
- **Cross-Platform** - Same code works on Windows, Linux, macOS

### Domain Model

#### Suite
- Groups related benchmark sessions
- Types: `HardwareReview`, `GameBenchmark`, `ComparisonSet`
- One-to-many relationship with Sessions

#### Session
- Contains hardware and game information
- Based on legacy `ISessionInfo` structure
- Properties:
  - Game: GameName, ProcessName, Comment
  - Hardware: Processor, Motherboard, SystemRam, GPU, GpuCount, Clocks
  - Drivers: BaseDriverVersion, DriverPackage, GPUDriverVersion
  - System: OS, ApiInfo, ResizableBar, WinGameMode, HAGS, PresentationMode, Resolution
  - Record source: SourceFilePath, SourceFileSize, SourceModifiedUtc, IndexVersion
  - List projection: DurationSeconds, RunCount, FrameCount, SparklineJson, HasPcLatency, HasDisplayChange
- One-to-many relationship with SessionRuns

A session either *is* a capture file - indexed by `RecordIndex`, with `SourceFilePath` set and no
runs stored, because the file remains the record - or was recorded by the service itself, in which
case it has no source file and its runs carry the data.

#### SessionRun
- Individual benchmark run with frame timing and sensor data
- Large arrays stored as JSON for efficiency
- Pre-computed metrics for fast queries:
  - FPS metrics: Max, P99, P95, Average, Median, P5, P1, P0.1, P0.01
  - Hardware metrics: AvgCpuTemp, AvgGpuTemp, AvgCpuPower, AvgGpuPower, AvgCpuUsage, AvgGpuUsage
- Based on legacy `ISessionRun`, `ISessionCaptureData`, `ISessionSensorData`

#### ComparisonSet and ComparisonSetItem
- A comparison saved under a name (unique, case ignored): its records in order, the user's name
  for each, and the comparison view's options as JSON (`OptionsJson`, shape `SchemaVersion`)
- `Revision` counts saves, so a save made against an older one is refused instead of written over
- An item names its record by `RecordId` **without** a foreign key to `Sessions`: a record deleted
  from the library stays in the sets that name it and is reported as missing; `Caption` keeps what
  it was called so the view can say which one is gone
- Numbers and frames are never stored; the view asks the analysis again when a set is opened
- Served by `Application/Comparison/ComparisonSets` under `/api/comparisons`

### Repository Pattern

RESTful repository interfaces and implementations:

- **ISuiteRepository** - CRUD operations for suites with filtering by type
- **ISessionRepository** - Session management with hardware/game filtering
- **ISessionRunRepository** - Run queries with metric-based filtering and sorting

All repositories support:
- Pagination (skip/take)
- Async operations
- Filtering and searching
- Aggregation (count)

## Database Location

**Default**: `%LocalAppData%\CapFrameX\capframex.db`

Custom paths supported via `CapFrameXDbContextFactory.Create(customPath)`.

Before the service changes the form of a database with something in it, it makes a copy beside it, `capframex-copy-<version>-<date>.db` (`DatabaseCopies`), and deletes it 14 days or more after the change.

## Usage

### Creating the Database

```csharp
using CapFrameX.Service.Data;

// Use default location
var context = CapFrameXDbContextFactory.Create();

// Or specify custom path
var context = CapFrameXDbContextFactory.Create("C:\\MyData\\capframex.db");

// Apply migrations
await context.Database.MigrateAsync();
```

### Using Repositories

```csharp
using CapFrameX.Service.Data.Repositories;

// Create context and repositories
var context = CapFrameXDbContextFactory.Create();
var suiteRepo = new SuiteRepository(context);
var sessionRepo = new SessionRepository(context);
var runRepo = new SessionRunRepository(context);

// Create a suite
var suite = await suiteRepo.CreateAsync(new Suite
{
    Id = Guid.NewGuid(),
    Name = "RTX 4090 Gaming Benchmark",
    Type = SuiteType.GameBenchmark,
    Description = "Performance testing with RTX 4090"
});

// Create a session
var session = await sessionRepo.CreateAsync(new Session
{
    Id = Guid.NewGuid(),
    SuiteId = suite.Id,
    GameName = "Cyberpunk 2077",
    ProcessName = "Cyberpunk2077.exe",
    Processor = "AMD Ryzen 9 7950X",
    Gpu = "NVIDIA RTX 4090",
    Os = "Windows 11 Pro",
    ApiInfo = "DirectX 12",
    ResolutionInfo = "3840x2160",
    GpuDriverVersion = "537.42"
});

// Create a run with metrics
var run = await runRepo.CreateAsync(new SessionRun
{
    Id = Guid.NewGuid(),
    SessionId = session.Id,
    SampleTime = 120.0,
    CaptureData = PackedText.Pack("{\"MsBetweenPresents\": [...]}"),
    SensorData = PackedText.Pack("{\"CPU Total\": {...}}"),
    AverageFps = 144.5,
    P1Fps = 120.0,
    P99Fps = 160.0,
    AvgGpuTemp = 72.5,
    AvgCpuTemp = 68.3
});
```

### Querying Data

```csharp
// Get all game benchmark suites
var gameSuites = await suiteRepo.GetAllAsync(type: SuiteType.GameBenchmark);

// Search sessions by game name
var cyberpunkSessions = await sessionRepo.SearchByGameAsync("Cyberpunk");

// Get sessions with specific hardware
var rtx4090Sessions = await sessionRepo.GetAllAsync(gpu: "RTX 4090");

// Get top performing runs
var topRuns = await runRepo.GetTopRunsAsync(metric: "AverageFps", count: 10);

// Get runs sorted by P1 FPS
var runs = await runRepo.GetAllAsync(
    sortBy: "P1Fps",
    descending: true,
    skip: 0,
    take: 50
);

// Filter runs by FPS range
var smoothRuns = await runRepo.GetAllAsync(
    minAverageFps: 60.0,
    maxAverageFps: 144.0
);
```

### REST API Integration

Repositories are designed for REST API consumption with:
- Pagination support
- Flexible filtering
- Sorting by multiple metrics
- Efficient queries using indexes

Example ASP.NET Core controller:

```csharp
[ApiController]
[Route("api/[controller]")]
public class SessionsController : ControllerBase
{
    private readonly ISessionRepository _repository;

    public SessionsController(ISessionRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public async Task<IActionResult> GetSessions(
        [FromQuery] string? gameName = null,
        [FromQuery] string? gpu = null,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        var sessions = await _repository.GetAllAsync(
            gameName: gameName,
            gpu: gpu,
            skip: skip,
            take: take
        );

        var total = await _repository.CountAsync(gameName: gameName);

        return Ok(new { sessions, total, skip, take });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetSession(Guid id, [FromQuery] bool includeRuns = false)
    {
        var session = await _repository.GetByIdAsync(id, includeRuns);
        return session == null ? NotFound() : Ok(session);
    }
}
```

## Migrations

`Microsoft.EntityFrameworkCore.Design` is **not** referenced here. It drags Roslyn and MSBuild
behind it, and even with `PrivateAssets=all` that reached the publish output: removing it took a
service publish from 85 files to 39 and dropped two `BuildHost-*` directories of build tooling.

It lives in `CapFrameX.Service.Windows/tools/CapFrameX.DatabaseTool` instead, which is the startup
project for the EF tools:

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> \
  --project CapFrameX.Service.Shared/src/CapFrameX.Service.Data \
  --startup-project CapFrameX.Service.Windows/tools/CapFrameX.DatabaseTool
```

Run `migrations remove` without `--no-build`: it removes the last migration of the assembly it
loads, so right after an `add` it would delete the migration before the new one and revert the
snapshot to match.

Without the `dotnet-ef` tool, a migration can be scaffolded through EF's own design-time services
from a small console project that references this one and `Microsoft.EntityFrameworkCore.Design`:
`AddEntityFrameworkDesignTimeServices`, `AddDbContextDesignTimeServices(context)`,
`SqliteDesignTimeServices.ConfigureDesignTimeServices`, then `IMigrationsScaffolder.ScaffoldMigration`
and `Save`. `AddComparisonSets` was made that way; EF 11's scaffolder named the class after the
migration id (`_20261208192316_AddComparisonSets`), renamed to `AddComparisonSets` like the others -
EF finds a migration by its `[Migration]` id, not by its class name.

The services apply pending migrations themselves at start (`DatabaseMigrationService`), so nothing
has to be run by hand on a user's machine.

## Database Schema

### Tables

- **Suites** - Benchmark suite collections
- **Sessions** - Individual benchmark sessions
- **SessionRuns** - Individual runs within sessions
- **ComparisonSets** - Saved comparisons
- **ComparisonSetItems** - The records of a saved comparison, in order

### Relationships

```
Suite (1) ──→ (N) Sessions
                   │
                   └──→ (N) SessionRuns
```

All relationships use cascade delete.

```
ComparisonSet (1) ──→ (N) ComparisonSetItems ··· RecordId (no foreign key) ··· Session
```

### Indexes

**Suites**:
- `Type`
- `CreatedAt`
- `(Type, CreatedAt)` - Composite

**Sessions**:
- `GameName`
- `ProcessName`
- `Processor`
- `Gpu`
- `CreatedAt`
- `(GameName, CreatedAt)` - Composite
- `(SuiteId, CreatedAt)` - Composite
- `SourceFilePath` - Unique, filtered to rows that have one, so one file cannot be indexed twice
- `IndexVersion` - Finds the rows a changed projection has to re-read

**SessionRuns**:
- `SessionId`
- `CreatedAt`
- `AverageFps`
- `P1Fps`
- `P99Fps`
- `(SessionId, CreatedAt)` - Composite

Indexes optimize common REST API queries for filtering and sorting.

## JSON Storage Strategy

Large arrays (frame timings, sensor data) are stored as JSON to avoid:
- Creating thousands of rows per run
- Complex joins on large datasets
- Database bloat

### Stored as JSON

Packed with Zstandard and with a checksum (`PackedText`, the only place that packs and unpacks); real captures take a little more than a quarter of their text.
A database from before 2026-12-25 may have the text itself in some rows, which is read as it is. In SQL only whether there is something can be asked (`IS NOT NULL`, `length`).

- `CaptureData` - Frame timing arrays (TimeInSeconds, MsBetweenPresents, etc.)
- `SensorData` - Hardware monitoring data (CPU/GPU temps, clocks, usage)
- `RtssFrameTimes` - RTSS frame times (optional)
- `PmdGpuPower` - PMD GPU power data (optional)
- `PmdCpuPower` - PMD CPU power data (optional)
- `PmdSystemPower` - PMD system power data (optional)

What the record list, its search and its filters read is in `Sessions` and not packed, `SparklineJson` and `InfoJson` included. A test sees to it that the list asks nothing of `SessionRuns`.

### Pre-computed Metrics

Key metrics are computed and stored as columns for fast queries:
- FPS percentiles (P99, P95, P1, etc.)
- Average hardware metrics (temps, power, usage)

This hybrid approach provides:
- Fast queries on metrics (indexed columns)
- Complete raw data preservation (JSON)
- Compact storage

## Testing

### Unit Tests

**SuiteRepositoryTests** (8 tests)
- CRUD operations
- Filtering by type
- Counting
- Cascade relationships

**SessionRepositoryTests** (9 tests)
- CRUD operations
- Filtering by game/hardware
- Search functionality
- Suite relationships

**SessionRunRepositoryTests** (11 tests)
- CRUD operations
- FPS range filtering
- Metric-based sorting
- Top performers queries
- Counting

### Running Tests

```bash
dotnet test CapFrameX.Service.Shared/tests/CapFrameX.Service.Data.Tests
```

The repository tests use the in-memory provider; `SchemaMigrationTests` applies the migrations to a
real SQLite file, because the in-memory provider ignores the relational constraints and indexes a
migration is supposed to produce.

## Design Decisions

### Why SQLite over Embedded PostgreSQL?

| Feature | SQLite | Embedded PostgreSQL |
|---------|--------|---------------------|
| Size | ~1MB | ~100MB |
| Installation | None | Complex |
| Platform | Single file | Platform-specific binaries |
| Performance | Excellent for local | Overkill for local |
| Complexity | Minimal | High |

For a desktop application storing local benchmark data, SQLite is the clear choice.

### Why JSON for Arrays?

Frame capture can produce 10,000+ samples per run. Traditional relational approach:
- ❌ 10,000 rows per run (millions of rows)
- ❌ Complex joins
- ❌ Database bloat
- ❌ Slow queries

JSON approach:
- ✅ 1 row per run
- ✅ Complete data preservation
- ✅ Fast metrics queries (indexed columns)
- ✅ Compact storage

### Why Repository Pattern?

- ✅ Clean separation of concerns
- ✅ Testable (in-memory provider)
- ✅ REST API-ready interfaces
- ✅ Encapsulates query complexity
- ✅ Supports dependency injection

## Comparison with Legacy

### Legacy (JSON Files)
- ✅ Simple storage
- ✅ Human-readable
- ❌ No querying capabilities
- ❌ No relationships
- ❌ Manual file management
- ❌ No filtering/sorting
- ❌ No aggregation

### New (SQLite + EF Core)
- ✅ Powerful queries (LINQ)
- ✅ Relationships enforced
- ✅ Indexes for performance
- ✅ Migrations for schema changes
- ✅ REST API integration
- ✅ Concurrent access
- ✅ ACID transactions
- ❌ Requires database knowledge

## Dependencies

- `Microsoft.EntityFrameworkCore.Sqlite` - SQLite provider
- `SQLitePCLRaw.bundle_e_sqlite3` - The native SQLite build, on Windows and Linux alike
- `Microsoft.Extensions.Hosting.Abstractions` - The migration step at start-up
- `Microsoft.Extensions.Logging.Abstractions` - Logging interface

`Microsoft.EntityFrameworkCore.Design` is deliberately absent; see Migrations below.

## Integration Notes

### Dependency Injection Setup

```csharp
// In Program.cs or Startup.cs
services.AddDbContext<CapFrameXDbContext>(options =>
    options.UseSqlite($"Data Source={CapFrameXDbContextFactory.GetDefaultDatabasePath()}"));

services.AddScoped<ISuiteRepository, SuiteRepository>();
services.AddScoped<ISessionRepository, SessionRepository>();
services.AddScoped<ISessionRunRepository, SessionRunRepository>();
```

### Migration on Startup

```csharp
// Apply migrations automatically
using var scope = app.Services.CreateScope();
var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();
await context.Database.MigrateAsync();
```

## Future Considerations

### Potential Enhancements
- Read-only query optimization (AsNoTracking)
- Batch operations (EF Core bulk extensions)
- Full-text search on game names
- Database compression for archival
- Export to CSV/Excel via repositories

### Scalability Notes
SQLite is limited to ~1TB database size, which should handle:
- ~1,000,000 runs (at ~1MB JSON each)
- Years of benchmark data
- Multiple user profiles

For cloud deployment or multi-user scenarios, consider migrating to PostgreSQL using same EF Core code.

## License

Part of CapFrameX - Frame capture and analysis tool
