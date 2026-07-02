using AIDriveAnalyzer.Data;
using AIDriveAnalyzer.Models;
using AIDriveAnalyzer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AIDriveAnalyzer.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AnalyzeController(
    IAnalysisRunner runner,
    IGoogleDriveService drive,
    AppDbContext db,
    ILogger<AnalyzeController> logger) : ControllerBase
{
    /// <summary>
    /// Diagnostic: lists every folder the authorized account can see, so you can confirm
    /// the exact name to use as RootFolderName.
    /// </summary>
    [HttpGet("folders")]
    public async Task<IActionResult> Folders(CancellationToken ct)
    {
        var folders = await drive.ListVisibleFoldersAsync(ct);
        return Ok(folders.Select(f => new { f.Id, f.Name }));
    }


    /// <summary>
    /// Triggers an analysis pass over the Drive folder in the background.
    /// Returns 202 if the run was started, 409 if one is already in progress.
    /// </summary>
    [HttpPost]
    public IActionResult Trigger()
    {
        if (!runner.TryStartBackgroundRun())
        {
            logger.LogInformation("Manual analyze request rejected; a run is already in progress");
            return Conflict(new { status = "running", message = "An analysis run is already in progress." });
        }

        logger.LogInformation("Manual analyze request accepted; run started in background");
        return Accepted(new { status = "started", message = "Analysis run started." });
    }

    /// <summary>Reports whether an analysis pass is currently running.</summary>
    [HttpGet("status")]
    public IActionResult Status() =>
        Ok(new { running = runner.IsRunning });

    /// <summary>
    /// Aggregate spend and usage across all analysed files, so you can watch the running total
    /// against your configured budget.
    /// </summary>
    [HttpGet("stats")]
    public async Task<IActionResult> Stats(CancellationToken ct)
    {
        var completed = db.AnalyzedFiles.Where(f => f.Status == AnalysisStatus.Completed);

        return Ok(new
        {
            totalFiles = await db.AnalyzedFiles.CountAsync(ct),
            completed = await completed.CountAsync(ct),
            failed = await db.AnalyzedFiles.CountAsync(f => f.Status == AnalysisStatus.Failed, ct),
            abandoned = await db.AnalyzedFiles.CountAsync(f => f.Status == AnalysisStatus.Abandoned, ct),
            totalCostUsd = await completed.SumAsync(f => f.CostUsd, ct),
            totalInputTokens = await completed.SumAsync(f => (long)f.InputTokens, ct),
            totalOutputTokens = await completed.SumAsync(f => (long)f.OutputTokens, ct),
            totalAudioMinutes = Math.Round(await completed.SumAsync(f => f.AudioSeconds, ct) / 60.0, 1)
        });
    }
}
