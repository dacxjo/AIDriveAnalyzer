using System.Diagnostics;
using System.Net.Http.Headers;
using AIDriveAnalyzer.Configuration;
using AIDriveAnalyzer.Data;
using AIDriveAnalyzer.Services;
using AIDriveAnalyzer.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Serilog;

// AI calls (Whisper transcription, Claude analysis) take far longer than the
// 10s/30s defaults of the standard resilience handler, so we widen the timeouts.
static void ConfigureAiResilience(HttpStandardResilienceOptions options)
{
    options.AttemptTimeout.Timeout = TimeSpan.FromMinutes(5);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(15);
    // SamplingDuration must be >= 2 * AttemptTimeout.
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(10);
}

var builder = WebApplication.CreateBuilder(args);

// --- Logging (Serilog) ---
// Under IIS the worker process (w3wp) working directory isn't the app folder, so anchor the log
// path to the binary's directory to keep logs next to the app (and avoid permission surprises).
var logPath = Path.Combine(AppContext.BaseDirectory, "logs", "aidrive-.log");
builder.Host.UseSerilog((context, config) =>
    config.ReadFrom.Configuration(context.Configuration)
        .WriteTo.Console()
        .WriteTo.File(logPath, rollingInterval: RollingInterval.Day));

// --- Configuration ---
// Secrets live in appsettings.Development.json locally (gitignored); appsettings.json ships only
// placeholders. ValidateConfiguration below fails fast if any required value is still missing.
builder.Services.Configure<AppSettings>(builder.Configuration.GetSection("AppSettings"));
var appSettings = builder.Configuration.GetSection("AppSettings").Get<AppSettings>() ?? new AppSettings();
var connectionString = builder.Configuration.GetConnectionString("Postgres");

ValidateConfiguration(appSettings, connectionString);

// --- Database (PostgreSQL via EF Core) ---
builder.Services.AddDbContext<AppDbContext>(opts => opts.UseNpgsql(connectionString));

// --- HTTP clients with resilience ---
builder.Services.AddHttpClient<ITranscriptionService, OpenAiTranscriptionService>(client =>
{
    client.BaseAddress = new Uri("https://api.openai.com/v1/");
    client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", appSettings.OpenAi.ApiKey);
    client.Timeout = TimeSpan.FromMinutes(15);
}).AddStandardResilienceHandler(ConfigureAiResilience);

builder.Services.AddHttpClient<IClaudeAnalysisService, ClaudeAnalysisService>(client =>
{
    client.BaseAddress = new Uri("https://api.anthropic.com/v1/");
    client.DefaultRequestHeaders.Add("x-api-key", appSettings.Anthropic.ApiKey);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
    client.Timeout = TimeSpan.FromMinutes(15);
}).AddStandardResilienceHandler(ConfigureAiResilience);

// --- Application services ---
builder.Services.AddSingleton<IPromptProvider, FilePromptProvider>();
builder.Services.AddSingleton<IGoogleDriveService, GoogleDriveService>();
builder.Services.AddScoped<IVideoFrameService, FfmpegVideoFrameService>();
builder.Services.AddScoped<IDriveAnalyzerOrchestrator, DriveAnalyzerOrchestrator>();
builder.Services.AddSingleton<IAnalysisRunner, AnalysisRunner>();

// --- Background daily task ---
builder.Services.AddHostedService<DailyAnalysisTask>();

// --- Web API ---
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Media processing depends on the ffmpeg/ffprobe binaries being on PATH (FFMpegCore shells out
// to them). Fail fast with a clear message instead of surfacing an opaque error mid-analysis.
EnsureMediaToolsAvailable(app.Logger);

// Apply pending EF Core migrations on startup.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSerilogRequestLogging();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

// Fails fast at startup if a required secret is missing, listing every offender at once so the
// operator can fix them in a single pass rather than discovering them one 401 at a time.
static void ValidateConfiguration(AppSettings settings, string? connectionString)
{
    var missing = new List<string>();

    void Require(string? value, string key)
    {
        // Treat blanks AND leftover template placeholders as missing — otherwise a value left
        // as "REPLACE_WITH_..." passes this check and fails much later with an opaque provider
        // error (e.g. OAuth invalid_client).
        if (string.IsNullOrWhiteSpace(value) ||
            value.Contains("REPLACE_WITH", StringComparison.OrdinalIgnoreCase))
        {
            missing.Add(key);
        }
    }

    Require(connectionString, "ConnectionStrings:Postgres");
    Require(settings.GoogleDrive.OAuthClientId, "AppSettings:GoogleDrive:OAuthClientId");
    Require(settings.GoogleDrive.OAuthClientSecret, "AppSettings:GoogleDrive:OAuthClientSecret");
    Require(settings.GoogleDrive.OAuthRefreshToken, "AppSettings:GoogleDrive:OAuthRefreshToken");
    Require(settings.OpenAi.ApiKey, "AppSettings:OpenAi:ApiKey");
    Require(settings.Anthropic.ApiKey, "AppSettings:Anthropic:ApiKey");

    if (missing.Count == 0)
        return;

    throw new InvalidOperationException(
        "Missing or placeholder configuration in appsettings.Development.json / appsettings.json: " +
        string.Join(", ", missing));
}

static void EnsureMediaToolsAvailable(Microsoft.Extensions.Logging.ILogger logger)
{
    foreach (var tool in new[] { "ffmpeg", "ffprobe" })
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });
            process!.WaitForExit();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Required media tool '{tool}' was not found on PATH. Install FFmpeg " +
                "(e.g. `brew install ffmpeg` / `apt install ffmpeg`) and ensure it is on PATH.", ex);
        }
    }

    logger.LogInformation("ffmpeg and ffprobe are available on PATH");
}
