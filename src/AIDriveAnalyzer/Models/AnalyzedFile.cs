namespace AIDriveAnalyzer.Models;

public class AnalyzedFile
{
    public Guid Id { get; set; }
    public string DriveFileId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string FolderId { get; set; } = string.Empty;
    public FileType FileType { get; set; }
    public AnalysisStatus Status { get; set; }
    public string? ResultDriveFileId { get; set; }
    public DateTime? AnalyzedAt { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>Number of failed attempts so far; when it reaches MaxAttempts the file is Abandoned.</summary>
    public int AttemptCount { get; set; }

    // --- Cost tracking (populated on successful analysis) ---
    /// <summary>Seconds of audio transcribed by Whisper (used to price transcription).</summary>
    public double AudioSeconds { get; set; }
    /// <summary>Claude input tokens billed for this file.</summary>
    public int InputTokens { get; set; }
    /// <summary>Claude output tokens billed for this file.</summary>
    public int OutputTokens { get; set; }
    /// <summary>Total estimated cost in USD (Whisper transcription + Claude analysis).</summary>
    public decimal CostUsd { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public enum FileType
{
    Mp3,
    Mp4
}

public enum AnalysisStatus
{
    Pending,
    Processing,
    Completed,
    Failed,
    /// <summary>Failed MaxAttempts times; will not be retried automatically.</summary>
    Abandoned
}
