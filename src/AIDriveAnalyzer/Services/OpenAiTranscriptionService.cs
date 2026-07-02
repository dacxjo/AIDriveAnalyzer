using System.Net.Http.Headers;
using AIDriveAnalyzer.Configuration;
using Microsoft.Extensions.Options;

namespace AIDriveAnalyzer.Services;

public class OpenAiTranscriptionService(
    HttpClient httpClient,
    IOptions<AppSettings> options,
    ILogger<OpenAiTranscriptionService> logger) : ITranscriptionService
{
    private readonly OpenAiSettings _settings = options.Value.OpenAi;

    public async Task<string> TranscribeAsync(string audioFilePath, CancellationToken ct = default)
    {
        logger.LogInformation("Transcribing {File}", Path.GetFileName(audioFilePath));

        await using var fileStream = File.OpenRead(audioFilePath);
        using var content = new MultipartFormDataContent();

        var fileContent = new StreamContent(fileStream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(GetMimeType(audioFilePath));
        content.Add(fileContent, "file", Path.GetFileName(audioFilePath));
        content.Add(new StringContent(_settings.WhisperModel), "model");
        content.Add(new StringContent("text"), "response_format");

        var response = await httpClient.PostAsync("audio/transcriptions", content, ct);
        response.EnsureSuccessStatusCode();

        var transcription = await response.Content.ReadAsStringAsync(ct);
        logger.LogInformation("Transcription complete ({Length} chars)", transcription.Length);
        return transcription;
    }

    internal static string GetMimeType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mp3" => "audio/mpeg",
            ".mp4" => "video/mp4",
            ".wav" => "audio/wav",
            ".m4a" => "audio/mp4",
            _ => "application/octet-stream"
        };
}
