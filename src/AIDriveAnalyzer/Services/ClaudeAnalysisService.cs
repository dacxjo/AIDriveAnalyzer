using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIDriveAnalyzer.Configuration;
using Microsoft.Extensions.Options;

namespace AIDriveAnalyzer.Services;

public class ClaudeAnalysisService(
    HttpClient httpClient,
    IPromptProvider prompts,
    IOptions<AppSettings> options,
    ILogger<ClaudeAnalysisService> logger) : IClaudeAnalysisService
{
    private readonly AnthropicSettings _settings = options.Value.Anthropic;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<ClaudeAnalysisResult> AnalyzeAudioAsync(string transcription, string fileName, CancellationToken ct = default)
    {
        logger.LogInformation("Analyzing audio transcription for {File} with Claude", fileName);

        var system = await prompts.RenderAsync("audio.system", ct: ct);
        var userText = await prompts.RenderAsync("audio.user", new Dictionary<string, string>
        {
            ["fileName"] = fileName,
            ["transcription"] = transcription
        }, ct);

        var content = new List<object>
        {
            new { type = "text", text = userText }
        };

        return await SendAsync(system, content, fileName, ct);
    }

    public async Task<ClaudeAnalysisResult> AnalyzeVideoAsync(
        string transcription,
        IReadOnlyList<VideoFrame> frames,
        string fileName,
        CancellationToken ct = default)
    {
        logger.LogInformation("Analyzing video transcription + {Count} frames for {File} with Claude",
            frames.Count, fileName);

        var system = await prompts.RenderAsync("video.system", ct: ct);
        var userText = await prompts.RenderAsync("video.user", new Dictionary<string, string>
        {
            ["fileName"] = fileName,
            ["transcription"] = transcription,
            ["frameCount"] = frames.Count.ToString()
        }, ct);

        var content = new List<object>
        {
            new { type = "text", text = userText }
        };

        foreach (var frame in frames)
        {
            content.Add(new
            {
                type = "text",
                text = $"Frame {frame.Index + 1}/{frames.Count} at {frame.Timestamp:hh\\:mm\\:ss} " +
                       $"(of {frame.TotalDuration:hh\\:mm\\:ss}):"
            });
            content.Add(new
            {
                type = "image",
                source = new
                {
                    type = "base64",
                    media_type = "image/jpeg",
                    data = frame.Base64Jpeg
                }
            });
        }

        return await SendAsync(system, content, fileName, ct);
    }

    private async Task<ClaudeAnalysisResult> SendAsync(string system, IReadOnlyList<object> content, string fileName, CancellationToken ct)
    {
        var request = new
        {
            model = _settings.Model,
            max_tokens = _settings.MaxTokens,
            system,
            messages = new[]
            {
                new { role = "user", content }
            }
        };

        using var httpContent = new StringContent(
            JsonSerializer.Serialize(request, JsonOptions), Encoding.UTF8, "application/json");

        var response = await httpClient.PostAsync("messages", httpContent, ct);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            logger.LogError("Claude API error {Status} for {File}: {Error}",
                response.StatusCode, fileName, error);
            response.EnsureSuccessStatusCode();
        }

        var payload = await response.Content.ReadFromJsonAsync<ClaudeResponse>(JsonOptions, ct)
                      ?? throw new InvalidOperationException("Empty response from Claude API");

        var markdown = string.Concat(
            payload.Content
                .Where(b => b.Type == "text" && !string.IsNullOrEmpty(b.Text))
                .Select(b => b.Text));

        if (string.IsNullOrWhiteSpace(markdown))
            throw new InvalidOperationException("Claude returned no text content");

        var inputTokens = payload.Usage?.InputTokens ?? 0;
        var outputTokens = payload.Usage?.OutputTokens ?? 0;
        logger.LogInformation("Claude analysis complete for {File} ({Length} chars, {InTok} in / {OutTok} out tokens)",
            fileName, markdown.Length, inputTokens, outputTokens);
        return new ClaudeAnalysisResult(markdown, inputTokens, outputTokens);
    }

    private sealed class ClaudeResponse
    {
        [JsonPropertyName("content")]
        public List<ContentBlock> Content { get; set; } = [];

        [JsonPropertyName("usage")]
        public UsageInfo? Usage { get; set; }
    }

    private sealed class UsageInfo
    {
        [JsonPropertyName("input_tokens")]
        public int InputTokens { get; set; }

        [JsonPropertyName("output_tokens")]
        public int OutputTokens { get; set; }
    }

    private sealed class ContentBlock
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("text")]
        public string? Text { get; set; }
    }
}
