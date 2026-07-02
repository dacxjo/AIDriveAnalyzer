# AIDriveAnalyzer — Complete guide (from 0 to running)

This guide explains **what** the project is, **how it's built** (what each folder and file does)
and **how to get it running from scratch**, step by step. It's written so that someone who
**doesn't have much technical experience** can follow it: each step says exactly what to do and
why.

---

## 1. What does this application do? (in one sentence)

It reviews a **Google Drive** folder, finds **audio (`.mp3`)** and **video (`.mp4`)** files,
**transcribes and analyzes them with artificial intelligence**, and saves a **report in `.md`
format** next to each original file.

It does this **automatically once a day**, and it can also be **triggered manually** with a web
request.

### A file's journey, told as a story

1. The app looks inside a Drive folder (named **`X`** by default) and all its subfolders.
2. It finds an audio or video file it hasn't analyzed yet.
3. It **downloads** it to a temporary folder on the server.
4. It **extracts the audio** (if it's a video) and **transcribes it to text** with **OpenAI Whisper**.
5. If it's a video, it also **takes several photos (frames)** spread across the video.
6. It hands the text (and the photos, if any) to **Claude** (Anthropic's AI), which writes an
   **analysis**.
7. It saves that analysis as a `name.analysis.md` file in **the same folder** as the original file,
   in Drive.
8. It records in a **PostgreSQL** database that the file is already done, so it **doesn't repeat it**
   next time.

---

## 2. What is it built with?

| Piece | What it's for |
|---|---|
| **C# + ASP.NET Core (.NET 8)** | The language and framework. It's the "engine" of the application. |
| **PostgreSQL** | Database. Remembers which files have already been analyzed. |
| **Entity Framework Core (EF Core)** | Translator between the code and the database (so you don't write SQL by hand). |
| **Google Drive API** | To read and write files in Drive. |
| **OpenAI Whisper** | Turns audio into text (transcription). |
| **Claude (Anthropic)** | Reads the text (and the images) and writes the analysis. |
| **FFmpeg** | External tool that cuts audio and extracts frames from video. |
| **Serilog** | Logging system: keeps a diary of what's happening. |

---

## 3. What does each folder and each file do?

The repository root is `AIDriveAnalyzer/`. The code lives in
`src/AIDriveAnalyzer/`. Here's what matters:

```
AIDriveAnalyzer/
├── README.md                     → Quick overview of the project
├── docs/
│   └── GUIA-COMPLETA.md          → This document
└── src/AIDriveAnalyzer/
    ├── Program.cs                → The "startup". Wires all the pieces together on launch.
    ├── appsettings.json          → Configuration (with example values, NO real keys).
    ├── appsettings.Development.json → Configuration for your local machine (your keys go here).
    ├── AIDriveAnalyzer.csproj    → List of the project's libraries/dependencies.
    │
    ├── Configuration/
    │   └── AppSettings.cs        → Configuration mold: defines what options exist.
    │
    ├── Models/
    │   └── AnalyzedFile.cs       → Record of an analyzed file (state, dates, errors…).
    │
    ├── Data/
    │   └── AppDbContext.cs       → Entry point to the database.
    │
    ├── Migrations/               → Instructions to create/update the database tables.
    │
    ├── Services/                 → The "real work", split into small pieces:
    │   ├── GoogleDriveService.cs        → Talks to Google Drive (list, download, upload).
    │   ├── OpenAiTranscriptionService.cs → Sends the audio to Whisper and receives the text.
    │   ├── FfmpegVideoFrameService.cs   → Uses FFmpeg: extracts audio, compresses, cuts, takes photos.
    │   ├── ClaudeAnalysisService.cs     → Sends text/images to Claude and receives the analysis.
    │   ├── DriveAnalyzerOrchestrator.cs → The "conductor": coordinates the whole flow.
    │   ├── AnalysisRunner.cs            → Ensures only ONE analysis runs at a time.
    │   ├── FilePromptProvider.cs        → Reads the instruction templates for the AI.
    │   └── I*.cs (interfaces)           → "Contracts": what each service knows how to do.
    │
    ├── Tasks/
    │   └── DailyAnalysisTask.cs  → The clock: triggers the automatic analysis every day.
    │
    ├── Controllers/
    │   └── AnalyzeController.cs  → The web "buttons" (endpoints) to trigger/query manually.
    │
    └── Prompts/                  → Instructions given to the AI, in editable text:
        ├── audio.system.md / audio.user.md  → For analyzing audio.
        └── video.system.md / video.user.md  → For analyzing video.
```

### How the pieces fit together (the flow inside)

- **`DailyAnalysisTask`** (the clock) or **`AnalyzeController`** (the web button) request an analysis.
- Both go through **`AnalysisRunner`**, which acts like a traffic light: if an analysis is already
  running, it doesn't start another (avoids duplicates and clashes).
- **`AnalysisRunner`** calls the **`DriveAnalyzerOrchestrator`** (the conductor).
- For each file, the orchestrator uses the specialists:
  `GoogleDriveService` (download/upload), `FfmpegVideoFrameService` (audio and photos),
  `OpenAiTranscriptionService` (text), and `ClaudeAnalysisService` (analysis).
- When done, it writes the result to Drive and saves the state in the database with
  **`AppDbContext`**.

### Details worth knowing

- **It doesn't repeat work:** before analyzing, it checks the database. If the file is already in the
  *Completed* state, it skips it.
- **Long audio/video:** the audio is compressed to a lightweight speech format (mono, 16 kHz) and, if
  it still exceeds Whisper's 25 MB limit, it's **split into chunks** and transcribed in parts.
- **Video:** the number of frames adapts to the duration (longer = more photos), with a minimum and
  a maximum to keep cost from blowing up.
- **Cleanup:** temporary files are deleted after each file is done.
- **Automatic migrations:** at startup, the app creates/updates the database tables by itself
  (`db.Database.Migrate()` in `Program.cs`). No need to create tables by hand.

---

## 4. Getting everything running from scratch

### Step 0 — Install what your computer needs

You need three things installed:

1. **.NET 8 SDK** — the engine to compile and run the project.
   Download it from <https://dotnet.microsoft.com/download>.
   To check it installed correctly, in the terminal:
   ```bash
   dotnet --version
   ```

2. **PostgreSQL** — the database.
   - On Mac: `brew install postgresql@16` and then `brew services start postgresql@16`.
   - Or use any PostgreSQL you already have (local or in the cloud).

3. **FFmpeg** — to process audio and video.
   ```bash
   brew install ffmpeg          # macOS
   # sudo apt install ffmpeg    # Linux (Debian/Ubuntu)
   ```
   Check with: `ffmpeg -version`.

### Step 1 — Get the keys (API keys)

You need **three credentials**:

1. **OpenAI (Whisper):** create an API key at <https://platform.openai.com/api-keys>.
2. **Anthropic (Claude):** create an API key at <https://console.anthropic.com/>.
3. **Google Drive (OAuth):** this has several steps; it's in **Section 5**.

> ⚠️ **Never commit these keys to the repository.** The `.gitignore` file is already set up to ignore
> the files with secrets, but be careful anyway.

### Step 2 — Create the database

Create an empty database named, for example, `aidrive`:

```bash
createdb aidrive
```

(No need to create tables: the app creates them by itself at startup.)

### Step 3 — Configure the application

Locally, edit **`src/AIDriveAnalyzer/appsettings.Development.json`** (create the file if it doesn't
exist, copying the structure of `appsettings.json`). Your real values go there:

```jsonc
{
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=aidrive;Username=postgres;Password=YOUR_PASSWORD"
  },
  "AppSettings": {
    "GoogleDrive": {
      "OAuthClientId": "YOUR_CLIENT_ID",
      "OAuthClientSecret": "YOUR_CLIENT_SECRET",
      "OAuthRefreshToken": "YOUR_REFRESH_TOKEN",
      "RootFolderName": "X"
    },
    "OpenAi":    { "ApiKey": "YOUR_OPENAI_KEY", "WhisperModel": "whisper-1" },
    "Anthropic": { "ApiKey": "YOUR_ANTHROPIC_KEY", "Model": "claude-sonnet-4-6", "MaxTokens": 4096 },
    "Analysis":  { "DailyRunTime": "02:00:00" }
  }
}
```

What each important setting means:

| Option | What it is |
|---|---|
| `ConnectionStrings:Postgres` | How to connect to your database (host, user, password, name). |
| `GoogleDrive:RootFolderName` | Name of the Drive folder to review (defaults to `X`). |
| `Analysis:DailyRunTime` | Time of the automatic daily analysis, **in UTC** (`HH:mm:ss`). |
| `Anthropic:Model` | Which Claude model to use. |

> 💡 **Safer:** instead of writing the keys into the file, you can pass them as **environment
> variables** (so they aren't saved in any file). For example:
> `AppSettings__OpenAi__ApiKey`, `AppSettings__Anthropic__ApiKey`,
> `AppSettings__GoogleDrive__OAuthRefreshToken`, `ConnectionStrings__Postgres`.

### Step 4 — Start the application

```bash
cd src/AIDriveAnalyzer
dotnet run
```

At startup, the app:
- applies the migrations (creates the tables if missing),
- leaves the program listening on a local address (something like `http://localhost:5000`, check the
  console for the exact port),
- and schedules the automatic daily analysis.

### Step 5 — Check that it works

With the app running, in another terminal:

```bash
# See which folders the account can see (useful to confirm the RootFolderName)
curl http://localhost:5000/api/analyze/folders

# Trigger an analysis manually (responds 202 if it started, 409 if one was already running)
curl -X POST http://localhost:5000/api/analyze

# Check whether an analysis is in progress
curl http://localhost:5000/api/analyze/status

# Verify the app is alive
curl http://localhost:5000/health
```

Watch the console (or the files in `logs/`) to follow the progress.

---

## 5. Google Drive access with OAuth

This is the trickiest part, so take it slow.

### What we're doing today (the current method)

The app gets into Drive by **impersonating a real user** (your Google account). To do that it uses a
**"refresh token"**: a kind of **long-lived master key** that lets it request "temporary keys"
(access tokens) over and over, without anyone having to open the browser or grant permission each
time. That way the server runs on its own, without any screens.

**How that refresh token is obtained today (by hand, "from the outside"):**

1. Go to **Google Cloud Console** (<https://console.cloud.google.com/>) and create (or pick) a
   project.
2. Enable the **Google Drive API** for that project.
3. Configure the **OAuth consent screen**.
4. Create credentials of type **OAuth client ID → Web application**. Creating them gives you a
   **Client ID** and a **Client Secret**.
   - Add as an *authorized redirect URI*: `https://developers.google.com/oauthplayground`.
5. Go to the **OAuth 2.0 Playground** (<https://developers.google.com/oauthplayground/>):
   - In the gear ⚙️ (top right) check *"Use your own OAuth credentials"* and paste your Client ID
     and Client Secret.
   - In the list on the left, select the Drive scope (permission).
   - Authorize with **your Google account** and accept the permissions.
   - Click *"Exchange authorization code for tokens"*: the **Refresh token** appears.
6. Copy that **Refresh token** and put it in the configuration as `OAuthRefreshToken` (along with the
   Client ID and the Client Secret).

With that, the app can now get into Drive without human intervention.

### Why this method works, but is **not ideal**

It works, but it has drawbacks worth knowing:

- **It's a manual and fragile process.** You have to click through several external screens
  (Playground). If someone has to repeat it, it's easy to make a mistake.
- **The token can expire.** If the Google app stays in **"Testing"** mode, the refresh token
  **expires after 7 days** and the application stops working until a new one is generated by hand.
  That causes "mysterious" failures every week.
- **It uses a third-party tool** (the Playground) for something that should be part of your own
  system. There's no clear record of who generated it or when.
- **It's mixed with hand-managed secrets.** Copying and pasting tokens invites errors and leaks.

---

## 6. The best way to do it (recommended)

Here we explain **how it should be done**, told in a simple way. The core idea is: **let the
application itself handle getting and renewing the permission**, instead of doing it by hand from the
outside.

### The idea, with an analogy

Think of the refresh token as **the key to your house**.

- **Current method:** you go to an **external locksmith** (the Playground), ask for a copy of the
  key, carry it in your pocket, and hand it to the butler (the app). If the copy was "temporary",
  after a week it stops working and you have to go back to the locksmith.
- **Recommended method:** the butler has a **"request permission" button**. The first time, you press
  that button, approve once from your browser, and **the butler stores the key in his own safe** (the
  database). From then on, the key renews itself, without you touching anything again.

### What to do, concretely (2 improvements that go together)

#### Improvement 1 — Publish the Google app in "Production" mode

In **Google Cloud Console → OAuth consent screen**, change the status from **"Testing"** to
**"In production"** and publish.

**Why it matters:** in production, the refresh token **stops expiring after 7 days**. It becomes
**long-lived**, so the app doesn't "fall over on its own" every week. This change alone already
eliminates the most annoying problem of the current method.

> Note: publishing may require verification from Google if the app were public for many users. For
> internal/personal use with a few accounts, it's usually enough to mark it as published and accept
> the "unverified app" warning.

#### Improvement 2 — Put the "request permission" inside the app itself

Instead of using the Playground, add **two internal buttons (endpoints)** to the application:

1. **`GET /api/google/connect`** → when you open it in the browser, it **redirects you to Google** so
   you sign in and approve the permissions **just once**.
2. **`GET /api/google/callback`** → Google returns you here after approving. The app receives the
   permission, **gets the refresh token and stores it itself** securely (for example, in the
   database, encrypted). No copying or pasting anything.

From that moment on:
- The app **reads the token from its own safe** at startup.
- When the temporary access token expires (roughly every hour), the app **renews it by itself** with
  the stored refresh token. Google's library already does this automatically.
- If the permission is ever revoked, the app **detects the problem and warns** (via log or alert), and
  only then does someone press "connect" once.

**How this changes the code (roughly):**

- Today, `GoogleDriveService` builds the credential from an `OAuthRefreshToken` that comes from the
  configuration (fixed, set by hand).
- With the improvement, that same service would **read the refresh token from the database** (stored
  by `/callback`), and would no longer depend on a value pasted into `appsettings`.
- A small store for the token (a new table, similar to `AnalyzedFile`) and the two connection
  endpoints are added.

### Wasn't there an even simpler option?

Yes, there's another option widely used on servers: a **"Service Account"**. It's like giving the
application **its own robot identity**, without needing any human to approve anything. Sounds ideal,
but it has an important catch for this case:

- A service account **has no storage of its own in Drive**, so it **can't save** the `.analysis.md`
  files in a normal folder.
- To make it work, you need either a **Shared Drive** from **Google Workspace**, or an
  **administrator** to grant it permission to "act on behalf of" a user (domain-wide delegation). That
  **requires Workspace and an administrator**.

That's why, if you work with a **regular Gmail account** and **without an administrator**, the **best
realistic option is Improvement 1 + Improvement 2**: keep using OAuth (so you can write to the user's
Drive, which does have storage), but do it **right**: a long-lived token and a connection flow
integrated into the app. If in the future this lives inside **Google Workspace with Shared Drives**,
then the **service account** becomes the cleanest option.

### Summary of the recommendation

| | Current method | Recommended method |
|---|---|---|
| Who generates the token? | You, by hand, in the Playground | The app itself, with one click from you the 1st time |
| Does it expire? | Yes, after 7 days (Testing mode) | No, with the app in "Production" |
| Where is it stored? | Pasted into the config by hand | In the database, stored by the app |
| Does it renew itself? | The access token does, but if the refresh expires, no | Yes, end to end |
| Risk of "mysterious" failures | High (falls over every week) | Low |

**In one sentence:** today we give the app a key made at an external locksmith that sometimes
expires; the best approach is to give the app a **button to request its own permanent key and store
it itself**.

---

## 7. Security notes

- The files with secrets (`appsettings.Development.json`, `credentials/`, `*.key`/`*.pem` keys,
  `service-account*.json`) are in `.gitignore`: they are **not committed** to the repository.
- `appsettings.json` (the one that is committed) contains only **example values**
  (`REPLACE_WITH_...`), never real keys.
- Prefer passing the secrets via **environment variables** on the production server.
- The Drive permission should be the **minimum necessary** for what the app does (read the files and
  write the reports).
