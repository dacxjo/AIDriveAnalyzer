# AIDriveAnalyzer

Backend service in **C# + ASP.NET Core (.NET 8)** that automatically analyzes audio (`.mp3`) and video (`.mp4`) files stored in Google Drive.

> 📘 **Starting from scratch or don't have much technical background?** Read the
> **[Complete guide (from 0 to running)](docs/GUIDE.md)**: it explains what each file does,
> how to get everything running step by step, and how to improve Google Drive access (OAuth).

## What does it do?

1. Walks a Google Drive root folder (named **`X`** by default) and its subfolders looking for `.mp3` and `.mp4` files.
2. Skips files that have already been analyzed (tracked in **PostgreSQL** via EF Core).
3. For each new file:
   - **mp3** → transcribes the audio with **OpenAI Whisper** → sends the transcription to **Claude** for analysis.
   - **mp4** → extracts the audio and transcribes it with Whisper, **extracts N frames** with FFmpeg, and sends transcription + images to **Claude** (multimodal analysis).
4. Saves Claude's analysis as a **`{name}.analysis.md`** file and uploads it to the **same folder** as the original file in Drive.

### Two ways to run

- **Automatic daily task** (`DailyAnalysisTask`, a `BackgroundService`) that runs at the configured time (UTC).
- **Manual endpoint** `POST /api/analyze` to trigger an analysis on demand.

## Prerequisites

- **.NET 8 SDK**
- **PostgreSQL** running
- **FFmpeg** installed and available on the `PATH` (used by FFMpegCore):
  ```bash
  brew install ffmpeg        # macOS
  # sudo apt install ffmpeg  # Debian/Ubuntu
  ```
- An **OpenAI API key** (Whisper) and an **Anthropic API key** (Claude).
- A **Google OAuth client** and a **refresh token** to access Drive (see below).

## Google Drive setup (headless OAuth)

> The service authenticates **as a real user** via an **OAuth refresh token** generated once
> out-of-band. At runtime there is no consent screen or browser: the backend only refreshes
> access tokens. It works with any account (Gmail or Workspace) and **without an administrator**.

The full procedure (creating the OAuth client, generating the refresh token with the OAuth Playground,
configuring the secrets, drawbacks, and the recommended way to do it) is in the
**[Complete guide](docs/GUIA-COMPLETA.md)** (sections 5 and 6).

Summary: create an **OAuth client ID (Web application)** in the Google Cloud Console, generate the
**refresh token** once, and provide `OAuthClientId`, `OAuthClientSecret`, and `OAuthRefreshToken`
via environment variables.

## Application configuration

Edit `appsettings.json` (production) or `appsettings.Development.json` (local). **Do not commit real keys to the repository.**

| Key | Description |
|---|---|
| `ConnectionStrings:Postgres` | PostgreSQL connection string. |
| `AppSettings:GoogleDrive:OAuthClientId` | OAuth client ID (Google Cloud Console). |
| `AppSettings:GoogleDrive:OAuthClientSecret` | OAuth client secret. |
| `AppSettings:GoogleDrive:OAuthRefreshToken` | Refresh token generated once ([Complete guide](docs/GUIA-COMPLETA.md)). |
| `AppSettings:GoogleDrive:RootFolderName` | Name of the root folder in Drive (defaults to `X`). |
| `AppSettings:OpenAi:ApiKey` | OpenAI API key. |
| `AppSettings:OpenAi:WhisperModel` | Transcription model (`whisper-1`). |
| `AppSettings:OpenAi:WhisperPricePerMinute` | USD per minute of audio (for cost calculation). Verify the current price. |
| `AppSettings:Anthropic:ApiKey` | Anthropic API key. |
| `AppSettings:Anthropic:Model` | Claude model (`claude-sonnet-4-6`). |
| `AppSettings:Anthropic:MaxTokens` | Maximum output tokens. |
| `AppSettings:Anthropic:InputPricePerMillionTokens` / `OutputPricePerMillionTokens` | USD per million input/output tokens. **Verify** against your model's current price. |
| `AppSettings:Analysis:FrameIntervalSeconds` | Target interval between frames (sec); the count adapts to the duration. |
| `AppSettings:Analysis:MinVideoFrames` / `MaxVideoFrames` | Lower/upper bound on frames per video. |
| `AppSettings:Analysis:TempDirectory` | Temporary working directory. |
| `AppSettings:Analysis:DailyRunTime` | Daily run time, `HH:mm:ss` format **in UTC**. |
| `AppSettings:Analysis:MaxFilesPerRun` | Max **new** files per run. `0` = no limit. |
| `AppSettings:Analysis:BudgetUsd` | Spend cap (USD) **per run** (Whisper + Claude). `0` = no limit. |
| `AppSettings:Analysis:MaxAttempts` | Number of failures before a file is marked `Abandoned` (no longer retried). `0` = retry forever. |

> The application **validates required secrets at startup** and aborts with a clear message listing
> the ones that are missing, instead of failing later with opaque 401 errors. It also verifies that
> `ffmpeg`/`ffprobe` are on the `PATH`.
>
> `AppSettings:Analysis:TempDirectory` is **optional**: if omitted, it uses the operating system's
> temp directory (portable across macOS/Linux/Windows).

## Cost control and limits

Each analyzed file records in the database the Claude **tokens** (input/output), the **seconds of
audio** transcribed, and the **estimated cost in USD** (Whisper + Claude, based on the configurable
prices). With that, there are two per-run guardrails:

- **`MaxFilesPerRun`**: processes at most N new files per run (already-completed files don't count).
- **`BudgetUsd`**: the run stops picking up new files as soon as the accumulated spend reaches the cap.
  Because a file's cost is only known once it finishes, a run can overshoot by at most one file.

When a run stops because of a limit, it logs it (`Analysis run stopped early: ...`) and records it
in the result's `StopReason`. Check the total spend at any time with `GET /api/analyze/stats`.

**Retry cap (`MaxAttempts`):** a file that fails is retried on subsequent runs, but after
`MaxAttempts` failures it moves to the `Abandoned` state and **is no longer retried** (this prevents a
corrupt file from spending money on every run). Only real failures count — a cancellation due to
shutdown does not add an attempt. To retry an abandoned file, change its `Status` in the database
(or delete its row) and it will run again.

> ⚠️ The default prices are indicative (Sonnet class / whisper-1). **Adjust them** to your model's
> real rate in `AppSettings:Anthropic` and `AppSettings:OpenAi` so the budget is accurate.

## Database (EF Core migrations)

The application applies pending migrations automatically at startup (`db.Database.Migrate()`).

To manage them manually:

```bash
cd src/AIDriveAnalyzer
dotnet tool install --global dotnet-ef        # once
dotnet ef migrations add <Name>               # create a new migration
dotnet ef database update                     # apply to the database
```

> If your installed SDK is .NET 10 and `dotnet-ef` complains about the .NET 8 runtime, export
> `DOTNET_ROLL_FORWARD=LatestMajor` before running the `dotnet ef` commands.

## Run

```bash
cd src/AIDriveAnalyzer
dotnet run
```

The API starts listening (by default on `http://localhost:5xxx`, see the console).

### Endpoints

| Method | Route | Description |
|---|---|---|
| `GET`  | `/api/analyze/folders` | Lists every folder the authorized account can see (to confirm the exact `RootFolderName`). |
| `POST` | `/api/analyze` | Triggers a background analysis. `202` if it started, `409` if one is already in progress. |
| `GET`  | `/api/analyze/status` | Reports whether an analysis is currently running. |
| `GET`  | `/api/analyze/stats` | Accumulated cost, tokens, and audio minutes across everything analyzed. |
| `GET`  | `/health` | Health check. |
| `GET`  | `/swagger` | OpenAPI UI (**Development environment only**). |

Example:

```bash
curl -X POST http://localhost:5000/api/analyze
```

## Deployment on IIS (Windows)

> ⚠️ **Read this whole section before deploying.** IIS can host the app, but its lifecycle (idle
> timeout and app-pool *recycling*) **clashes with the background daily task**: if the app pool
> shuts down due to inactivity, the internal timer dies and **the daily analysis stops running**.

**1. Server requirements**
- **.NET Hosting Bundle** (ASP.NET Core Runtime + ANCM module). Install it *after* IIS and restart IIS (`iisreset`).
- **FFmpeg on the system `PATH`** (not just your user's), so the app-pool identity can see it. Restart after installing. If missing, the app **won't start** (startup validation) — you'll see the error in the stdout log / Event Viewer.

**2. Publish**
```bash
cd src/AIDriveAnalyzer
dotnet publish -c Release -o publish   # also generates web.config with the ANCM handler
```
Copy the `publish/` folder to the server.

**3. App pool (critical for the daily task to survive)**
- **.NET CLR = "No Managed Code"**.
- **Start Mode = `AlwaysRunning`**.
- **Idle Time-out (min) = `0`** (so it never shuts down due to inactivity).
- On the site: **Preload Enabled = `true`** (requires the IIS *Application Initialization* feature).
- Review *Recycling*: a recycle in the middle of an analysis **interrupts** the run (it's idempotent: the file is left incomplete and resumes on the next run), but a recycle right at the scheduled time can skip that day. Set recycling to a time outside the analysis window.

**4. Secrets in production**
On IIS the environment is **Production**, so **`appsettings.Development.json` is NOT loaded**. Put the secrets in an **`appsettings.Production.json`** next to the executable on the server (it's in `.gitignore`, not published). If they're missing, the app aborts at startup with the list of what's missing.

**5. Recommended: decouple scheduling from IIS**
Instead of relying on the internal timer, use the **Windows Task Scheduler** to call the endpoint once a day — it's much more reliable under IIS:
```powershell
# Daily task at 02:00 that triggers the analysis
curl.exe -X POST http://localhost/api/analyze
```
This way the trigger doesn't depend on the app pool being "alive" at that instant (when the request arrives, IIS spins up the process). You can keep the internal timer as a backup or set `DailyRunTime` to a time you don't use.

## Tests

Unit tests (xUnit) of the pure logic (frame counting, next daily run calculation,
Drive query escaping, file-type resolution, prompt token substitution):

```bash
dotnet test
```

> If your only installed runtime is .NET 10, export `DOTNET_ROLL_FORWARD=LatestMajor` before `dotnet test`.

## Architecture

```
Program.cs                 → DI, Serilog, EF Core, HttpClients with resilience, hosted service
Configuration/AppSettings  → configuration POCO
Models/AnalyzedFile        → EF entity (per-file state, unique index on DriveFileId)
Data/AppDbContext          → DbContext (enums as strings, automatic timestamps)
Services/
  GoogleDriveService       → OAuth refresh token (headless), list/download/upload
  OpenAiTranscriptionService → Whisper (multipart HTTP)
  FfmpegVideoFrameService  → extracts audio and frames (FFMpegCore)
  ClaudeAnalysisService    → analysis with Claude (text and multimodal)
  DriveAnalyzerOrchestrator → orchestrates the full per-file flow
  AnalysisRunner           → guarantees a single run at a time (manual + daily)
Tasks/DailyAnalysisTask    → BackgroundService with a daily timer
Controllers/AnalyzeController → manual endpoint
```

## Security

- Secrets go in `appsettings.Development.json` (local), which is in `.gitignore`; `appsettings.json` (versioned) contains **only placeholders**.
- `credentials/`, `*.pem`, `*.key`, and `.env*` are also in `.gitignore`.
- The app **validates required secrets at startup** (fail-fast).
