using AIDriveAnalyzer.Configuration;
using FFMpegCore;
using FFMpegCore.Arguments;
using FFMpegCore.Enums;
using Microsoft.Extensions.Options;

namespace AIDriveAnalyzer.Services;

public class FfmpegVideoFrameService(
    IOptions<AppSettings> options,
    ILogger<FfmpegVideoFrameService> logger) : IVideoFrameService
{
    private readonly AnalysisSettings _settings = options.Value.Analysis;

    public async Task<string> ExtractAudioAsync(string videoPath, string outputAudioPath, CancellationToken ct = default)
    {
        logger.LogInformation("Extracting audio from {Video}", Path.GetFileName(videoPath));

        await FFMpegArguments
            .FromFileInput(videoPath)
            .OutputToFile(outputAudioPath, overwrite: true, options => ApplySpeechPreset(options)
                .DisableChannel(Channel.Video))
            .CancellableThrough(ct)
            .ProcessAsynchronously();

        return outputAudioPath;
    }

    public async Task<string> CompressAudioAsync(string inputAudioPath, string outputAudioPath, CancellationToken ct = default)
    {
        logger.LogInformation("Compressing audio {File} for transcription", Path.GetFileName(inputAudioPath));

        await FFMpegArguments
            .FromFileInput(inputAudioPath)
            .OutputToFile(outputAudioPath, overwrite: true, options => ApplySpeechPreset(options))
            .CancellableThrough(ct)
            .ProcessAsynchronously();

        return outputAudioPath;
    }

    public async Task<IReadOnlyList<string>> SplitAudioForTranscriptionAsync(
        string audioPath, long maxBytes, int chunkSeconds, string outputDir, CancellationToken ct = default)
    {
        var size = new FileInfo(audioPath).Length;
        if (size <= maxBytes)
            return [audioPath];

        var chunkDir = Path.Combine(outputDir, $"chunks_{Guid.NewGuid():N}");
        Directory.CreateDirectory(chunkDir);
        var pattern = Path.Combine(chunkDir, "chunk_%03d.mp3");

        logger.LogInformation(
            "Audio {File} is {Size:N0} bytes (> {Max:N0}); splitting into {Seconds}s chunks",
            Path.GetFileName(audioPath), size, maxBytes, chunkSeconds);

        await FFMpegArguments
            .FromFileInput(audioPath)
            .OutputToFile(pattern, overwrite: true, options => options
                .WithCustomArgument($"-f segment -segment_time {chunkSeconds} -c copy"))
            .CancellableThrough(ct)
            .ProcessAsynchronously();

        var chunks = Directory.GetFiles(chunkDir, "chunk_*.mp3").OrderBy(p => p, StringComparer.Ordinal).ToList();
        logger.LogInformation("Split {File} into {Count} chunk(s)", Path.GetFileName(audioPath), chunks.Count);
        return chunks;
    }

    // Speech-to-text preset: mono, 16 kHz, low bitrate. Whisper resamples to 16 kHz mono
    // internally, so this loses no transcription accuracy while fitting far more audio under
    // the API's 25 MB upload limit (~1.8h at 32 kbps vs ~25 min at the default ~128 kbps).
    private static FFMpegArgumentOptions ApplySpeechPreset(FFMpegArgumentOptions options) => options
        .WithAudioCodec("libmp3lame")
        .WithAudioSamplingRate(16000)
        .WithAudioBitrate(32)
        .WithCustomArgument("-ac 1");

    // Scale frame count with duration (one frame per FrameIntervalSeconds), clamped to
    // [MinVideoFrames, MaxVideoFrames] so short clips aren't over-sampled and long ones
    // don't blow up Claude image tokens / request size.
    private int ResolveFrameCount(TimeSpan duration) =>
        ResolveFrameCount(duration, _settings.FrameIntervalSeconds, _settings.MinVideoFrames, _settings.MaxVideoFrames);

    internal static int ResolveFrameCount(TimeSpan duration, int intervalSeconds, int minFrames, int maxFrames)
    {
        var interval = Math.Max(1, intervalSeconds);
        var byDuration = (int)Math.Ceiling(duration.TotalSeconds / interval);
        return Math.Clamp(byDuration, minFrames, maxFrames);
    }

    public async Task<TimeSpan> GetDurationAsync(string mediaPath, CancellationToken ct = default)
    {
        var probe = await FFProbe.AnalyseAsync(mediaPath, cancellationToken: ct);
        return probe.Duration;
    }

    public async Task<IReadOnlyList<VideoFrame>> ExtractFramesAsync(string videoPath, CancellationToken ct = default)
    {
        var probe = await FFProbe.AnalyseAsync(videoPath, cancellationToken: ct);
        var duration = probe.Duration;

        if (duration == TimeSpan.Zero)
            return [];

        var frameCount = ResolveFrameCount(duration);
        logger.LogInformation("Extracting {Count} frames from {Video} ({Duration})",
            frameCount, Path.GetFileName(videoPath), duration);

        var frames = new List<VideoFrame>();
        var tempDir = Path.Combine(_settings.TempDirectory, $"frames_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            for (var i = 0; i < frameCount; i++)
            {
                ct.ThrowIfCancellationRequested();

                // Spread frames evenly: skip first and last second to avoid black frames
                var fraction = (double)(i + 1) / (frameCount + 1);
                var timestamp = TimeSpan.FromSeconds(duration.TotalSeconds * fraction);
                var framePath = Path.Combine(tempDir, $"frame_{i:D3}.jpg");

                await FFMpegArguments
                    .FromFileInput(videoPath, verifyExists: true, options => options
                        .Seek(timestamp))
                    .OutputToFile(framePath, overwrite: true, options => options
                        .WithFrameOutputCount(1)
                        .WithVideoCodec("mjpeg"))
                    .CancellableThrough(ct)
                    .ProcessAsynchronously();

                var bytes = await File.ReadAllBytesAsync(framePath, ct);
                frames.Add(new VideoFrame(i, timestamp, duration, Convert.ToBase64String(bytes)));
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        logger.LogInformation("Extracted {Count} frames from {Video}", frames.Count, Path.GetFileName(videoPath));
        return frames;
    }
}
