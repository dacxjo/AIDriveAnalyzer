namespace AIDriveAnalyzer.Services;

public record VideoFrame(int Index, TimeSpan Timestamp, TimeSpan TotalDuration, string Base64Jpeg);

public interface IVideoFrameService
{
    Task<string> ExtractAudioAsync(string videoPath, string outputAudioPath, CancellationToken ct = default);

    /// <summary>Re-encodes any audio file to the low-bitrate speech preset used for transcription.</summary>
    Task<string> CompressAudioAsync(string inputAudioPath, string outputAudioPath, CancellationToken ct = default);

    /// <summary>
    /// Returns the audio split into chunks small enough to upload to Whisper. If the file is already
    /// under <paramref name="maxBytes"/>, returns a single-element list with the original path.
    /// </summary>
    Task<IReadOnlyList<string>> SplitAudioForTranscriptionAsync(
        string audioPath, long maxBytes, int chunkSeconds, string outputDir, CancellationToken ct = default);

    /// <summary>
    /// Extracts frames spread evenly across the video. The number of frames adapts to the
    /// video's duration (see <see cref="Configuration.AnalysisSettings.FrameIntervalSeconds"/>).
    /// </summary>
    Task<IReadOnlyList<VideoFrame>> ExtractFramesAsync(string videoPath, CancellationToken ct = default);

    /// <summary>Returns the media duration (used to price Whisper transcription, billed per minute).</summary>
    Task<TimeSpan> GetDurationAsync(string mediaPath, CancellationToken ct = default);
}
