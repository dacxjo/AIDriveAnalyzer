using System.Text;
using AIDriveAnalyzer.Configuration;
using AIDriveAnalyzer.Data;
using AIDriveAnalyzer.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AIDriveAnalyzer.Services;

public class DriveAnalyzerOrchestrator(
    IGoogleDriveService drive,
    ITranscriptionService transcription,
    IVideoFrameService videoFrames,
    IClaudeAnalysisService claude,
    AppDbContext db,
    IOptions<AppSettings> options,
    ILogger<DriveAnalyzerOrchestrator> logger) : IDriveAnalyzerOrchestrator
{
    private readonly AnalysisSettings _settings = options.Value.Analysis;
    private readonly OpenAiSettings _openAi = options.Value.OpenAi;
    private readonly AnthropicSettings _anthropic = options.Value.Anthropic;

    public async Task<AnalysisRunResult> RunAsync(CancellationToken ct = default)
    {
        logger.LogInformation("Starting Drive analysis run");

        var mediaFiles = await drive.GetMediaFilesAsync(ct);
        logger.LogInformation("Discovered {Count} media files in Drive", mediaFiles.Count);

        // Load, in a single query, the ids we must skip: already completed, or abandoned after too
        // many failed attempts (so a permanently-failing file isn't reprocessed and re-billed).
        var mediaIds = mediaFiles.Select(f => f.Id).ToList();
        var skipIds = (await db.AnalyzedFiles
            .Where(f => (f.Status == AnalysisStatus.Completed || f.Status == AnalysisStatus.Abandoned)
                        && mediaIds.Contains(f.DriveFileId))
            .Select(f => f.DriveFileId)
            .ToListAsync(ct)).ToHashSet();

        var processed = 0;
        var skipped = 0;
        var failed = 0;
        var runCost = 0m;
        string? stopReason = null;

        foreach (var file in mediaFiles)
        {
            ct.ThrowIfCancellationRequested();

            if (skipIds.Contains(file.Id))
            {
                logger.LogDebug("Skipping already-processed file {Name} ({Id})", file.Name, file.Id);
                skipped++;
                continue;
            }

            // Guardrails: stop picking up new files once we hit the per-run file cap or spend cap.
            if (_settings.MaxFilesPerRun > 0 && processed >= _settings.MaxFilesPerRun)
            {
                stopReason = $"Reached MaxFilesPerRun ({_settings.MaxFilesPerRun})";
                break;
            }
            if (_settings.BudgetUsd > 0 && runCost >= _settings.BudgetUsd)
            {
                stopReason = $"Reached BudgetUsd ({_settings.BudgetUsd:0.####} USD); spent {runCost:0.####}";
                break;
            }

            try
            {
                runCost += await ProcessFileAsync(file, ct);
                processed++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // clean shutdown — don't record it as a per-file failure
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogError(ex, "Failed to analyze {Name} ({Id})", file.Name, file.Id);
                await RecordFailureAsync(file, ex.Message, ct);
            }
        }

        if (stopReason is not null)
            logger.LogWarning("Analysis run stopped early: {Reason}", stopReason);

        var result = new AnalysisRunResult(mediaFiles.Count, processed, skipped, failed, runCost, stopReason);
        logger.LogInformation("Analysis run complete: {@Result}", result);
        return result;
    }

    private async Task<decimal> ProcessFileAsync(DriveFile file, CancellationToken ct)
    {
        var fileType = ResolveFileType(file);
        var record = await GetOrCreateRecordAsync(file, fileType, ct);

        record.Status = AnalysisStatus.Processing;
        record.ErrorMessage = null;
        await db.SaveChangesAsync(ct);

        var workDir = Path.Combine(_settings.TempDirectory, $"aidrive_{record.Id:N}");
        Directory.CreateDirectory(workDir);

        try
        {
            // Drive names may contain path separators; keep the download inside workDir.
            var localPath = Path.Combine(workDir, Path.GetFileName(file.Name));
            await drive.DownloadFileAsync(file.Id, localPath, ct);

            var analysis = fileType == FileType.Mp3
                ? await AnalyzeAudioAsync(localPath, workDir, file, ct)
                : await AnalyzeVideoAsync(localPath, workDir, file, ct);

            var resultFileName = $"{Path.GetFileNameWithoutExtension(file.Name)}.analysis.md";
            var resultId = await drive.UploadMarkdownAsync(
                file.FolderId, resultFileName, analysis.Markdown, record.ResultDriveFileId, ct);

            var cost = AnalysisCost.Total(
                analysis.AudioSeconds, analysis.InputTokens, analysis.OutputTokens,
                _openAi.WhisperPricePerMinute,
                _anthropic.InputPricePerMillionTokens,
                _anthropic.OutputPricePerMillionTokens);

            record.Status = AnalysisStatus.Completed;
            record.ResultDriveFileId = resultId;
            record.AnalyzedAt = DateTime.UtcNow;
            record.AudioSeconds = analysis.AudioSeconds;
            record.InputTokens = analysis.InputTokens;
            record.OutputTokens = analysis.OutputTokens;
            record.CostUsd = cost;
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Analyzed {Name} -> {ResultFile} (cost {Cost:0.####} USD)",
                file.Name, resultFileName, cost);
            return cost;
        }
        finally
        {
            if (Directory.Exists(workDir))
                Directory.Delete(workDir, recursive: true);
        }
    }

    private async Task<AnalysisOutput> AnalyzeAudioAsync(string audioPath, string workDir, DriveFile file, CancellationToken ct)
    {
        // Source .mp3 files arrive at their original bitrate; re-encode to the speech preset
        // so a large file (e.g. a 50 MB / ~50 min recording) fits Whisper's 25 MB limit.
        var compressedPath = Path.Combine(workDir, $"{Path.GetFileNameWithoutExtension(file.Name)}.speech.mp3");
        await videoFrames.CompressAudioAsync(audioPath, compressedPath, ct);
        TryDeleteFile(audioPath);

        var audioSeconds = (await videoFrames.GetDurationAsync(compressedPath, ct)).TotalSeconds;
        var text = await TranscribeAudioAsync(compressedPath, workDir, ct);
        var analysis = await claude.AnalyzeAudioAsync(text, file.Name, ct);
        return new AnalysisOutput(analysis.Markdown, analysis.InputTokens, analysis.OutputTokens, audioSeconds);
    }

    private async Task<AnalysisOutput> AnalyzeVideoAsync(string videoPath, string workDir, DriveFile file, CancellationToken ct)
    {
        var audioPath = Path.Combine(workDir, $"{Path.GetFileNameWithoutExtension(file.Name)}.mp3");
        await videoFrames.ExtractAudioAsync(videoPath, audioPath, ct);
        var frames = await videoFrames.ExtractFramesAsync(videoPath, ct);
        var audioSeconds = (await videoFrames.GetDurationAsync(audioPath, ct)).TotalSeconds;

        // The source video (often several GB for high-bitrate 4K footage) is no longer needed
        // once audio and frames are extracted — delete it to free disk during the slow analysis.
        TryDeleteFile(videoPath);

        var text = await TranscribeAudioAsync(audioPath, workDir, ct);
        var analysis = await claude.AnalyzeVideoAsync(text, frames, file.Name, ct);
        return new AnalysisOutput(analysis.Markdown, analysis.InputTokens, analysis.OutputTokens, audioSeconds);
    }

    private sealed record AnalysisOutput(string Markdown, int InputTokens, int OutputTokens, double AudioSeconds);

    private async Task<string> TranscribeAudioAsync(string audioPath, string workDir, CancellationToken ct)
    {
        var chunks = await videoFrames.SplitAudioForTranscriptionAsync(
            audioPath, _settings.MaxAudioUploadBytes, _settings.AudioChunkSeconds, workDir, ct);

        if (chunks.Count == 1)
            return await transcription.TranscribeAsync(chunks[0], ct);

        var sb = new StringBuilder();
        for (var i = 0; i < chunks.Count; i++)
        {
            logger.LogInformation("Transcribing chunk {Index}/{Count}", i + 1, chunks.Count);
            var part = await transcription.TranscribeAsync(chunks[i], ct);
            sb.Append(part);
            if (part.Length > 0 && part[^1] != '\n')
                sb.Append('\n');
        }
        return sb.ToString();
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not delete temp file {Path}", path);
        }
    }

    private async Task<AnalyzedFile> GetOrCreateRecordAsync(DriveFile file, FileType fileType, CancellationToken ct)
    {
        var record = await db.AnalyzedFiles.FirstOrDefaultAsync(f => f.DriveFileId == file.Id, ct);
        if (record is not null)
            return record;

        record = new AnalyzedFile
        {
            DriveFileId = file.Id,
            FileName = file.Name,
            FolderName = file.FolderName,
            FolderId = file.FolderId,
            FileType = fileType,
            Status = AnalysisStatus.Pending
        };
        db.AnalyzedFiles.Add(record);
        await db.SaveChangesAsync(ct);
        return record;
    }

    private async Task RecordFailureAsync(DriveFile file, string error, CancellationToken ct)
    {
        try
        {
            var record = await db.AnalyzedFiles.FirstOrDefaultAsync(f => f.DriveFileId == file.Id, ct);
            if (record is null)
                return;

            record.AttemptCount++;
            var abandoned = ShouldAbandon(record.AttemptCount, _settings.MaxAttempts);
            record.Status = abandoned ? AnalysisStatus.Abandoned : AnalysisStatus.Failed;
            record.ErrorMessage = error.Length > 2000 ? error[..2000] : error;
            await db.SaveChangesAsync(ct);

            if (abandoned)
                logger.LogWarning("Abandoning {Name} ({Id}) after {Attempts} failed attempt(s); it will not be retried",
                    file.Name, file.Id, record.AttemptCount);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not persist failure state for {Id}", file.Id);
        }
    }

    /// <summary>A file is abandoned once it has failed <paramref name="maxAttempts"/> times (0 = never).</summary>
    internal static bool ShouldAbandon(int attemptCount, int maxAttempts) =>
        maxAttempts > 0 && attemptCount >= maxAttempts;

    internal static FileType ResolveFileType(DriveFile file)
    {
        if (file.MimeType == "video/mp4" || file.Name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            return FileType.Mp4;

        if (file.MimeType == "audio/mpeg" || file.Name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            return FileType.Mp3;

        throw new NotSupportedException(
            $"Unsupported media type for '{file.Name}' (mimeType: {file.MimeType}); expected mp3 or mp4");
    }
}
