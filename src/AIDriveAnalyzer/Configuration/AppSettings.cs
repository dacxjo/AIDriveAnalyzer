namespace AIDriveAnalyzer.Configuration;

public class AppSettings
{
    public GoogleDriveSettings GoogleDrive { get; set; } = new();
    public OpenAiSettings OpenAi { get; set; } = new();
    public AnthropicSettings Anthropic { get; set; } = new();
    public AnalysisSettings Analysis { get; set; } = new();
}

public class GoogleDriveSettings
{
    /// <summary>OAuth 2.0 client ID (created in Google Cloud Console) used to refresh access tokens.</summary>
    public string OAuthClientId { get; set; } = string.Empty;

    /// <summary>OAuth 2.0 client secret paired with <see cref="OAuthClientId"/>.</summary>
    public string OAuthClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Long-lived OAuth refresh token, minted once out-of-band for the target Google account
    /// (see docs/GUIA-COMPLETA.md). The service exchanges it for access tokens headlessly —
    /// no interactive consent at runtime. Treat as a secret; inject via environment variable.
    /// </summary>
    public string OAuthRefreshToken { get; set; } = string.Empty;

    /// <summary>Arbitrary key identifying the cached credential in memory; not sent to Google.</summary>
    public string OAuthUser { get; set; } = "aidrive";

    public string RootFolderName { get; set; } = "X";
}

public class OpenAiSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string WhisperModel { get; set; } = "whisper-1";

    /// <summary>
    /// USD billed per minute of transcribed audio. Default is the published whisper-1 price;
    /// verify against current OpenAI pricing. Used only for cost tracking / budget enforcement.
    /// </summary>
    public decimal WhisperPricePerMinute { get; set; } = 0.006m;
}

public class AnthropicSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "claude-sonnet-4-6";
    public int MaxTokens { get; set; } = 4096;

    /// <summary>
    /// USD per 1,000,000 input tokens. Defaults are Sonnet-class list prices — VERIFY against the
    /// current Anthropic pricing for your configured <see cref="Model"/>. Used for cost tracking.
    /// </summary>
    public decimal InputPricePerMillionTokens { get; set; } = 3.00m;

    /// <summary>USD per 1,000,000 output tokens (see <see cref="InputPricePerMillionTokens"/>).</summary>
    public decimal OutputPricePerMillionTokens { get; set; } = 15.00m;
}

public class AnalysisSettings
{
    /// <summary>
    /// Target spacing between extracted video frames. The frame count scales with the video's
    /// duration (duration / interval), then is clamped to [<see cref="MinVideoFrames"/>,
    /// <see cref="MaxVideoFrames"/>] so short clips aren't over-sampled and long ones don't
    /// blow up cost/latency/request size.
    /// </summary>
    public int FrameIntervalSeconds { get; set; } = 90;

    /// <summary>Lower bound on frames per video, so even very short clips get some visual coverage.</summary>
    public int MinVideoFrames { get; set; } = 6;

    /// <summary>Upper bound on frames per video, capping Claude image tokens and request size.</summary>
    public int MaxVideoFrames { get; set; } = 20;

    public string TempDirectory { get; set; } = Path.GetTempPath();
    public TimeSpan DailyRunTime { get; set; } = TimeSpan.FromHours(2);

    /// <summary>Audio larger than this is split before transcription (stays under Whisper's 25 MB upload limit).</summary>
    public long MaxAudioUploadBytes { get; set; } = 24 * 1024 * 1024;

    /// <summary>Duration of each chunk (seconds) when an audio file must be split for transcription.</summary>
    public int AudioChunkSeconds { get; set; } = 1200;

    /// <summary>
    /// Maximum number of (new) files to process in a single run. <c>0</c> means unlimited.
    /// Already-completed files are skipped and do not count toward this limit.
    /// </summary>
    public int MaxFilesPerRun { get; set; } = 0;

    /// <summary>
    /// Per-run spending cap in USD (Whisper + Claude). Once a run's accumulated cost reaches this
    /// value it stops picking up new files. <c>0</c> means no budget limit. Because a file's cost is
    /// only known after processing it, a run may overshoot by at most one file.
    /// </summary>
    public decimal BudgetUsd { get; set; } = 0m;

    /// <summary>
    /// Maximum number of failed attempts before a file is marked <c>Abandoned</c> and skipped on
    /// future runs — this stops a permanently-failing file (corrupt, unsupported) from being
    /// reprocessed (and re-billed) every single run. <c>0</c> means retry forever.
    /// </summary>
    public int MaxAttempts { get; set; } = 3;
}
