namespace AIDriveAnalyzer.Services;

/// <summary>
/// File-backed <see cref="IPromptProvider"/>. Reads each template fresh from disk on every
/// call so edits to the <c>.md</c> files take effect without a restart. The files are copied
/// next to the binary (see the csproj), so they resolve relative to the app base directory.
/// </summary>
public class FilePromptProvider(ILogger<FilePromptProvider> logger) : IPromptProvider
{
    private static readonly string PromptsDir = Path.Combine(AppContext.BaseDirectory, "Prompts");

    public async Task<string> RenderAsync(
        string templateName,
        IReadOnlyDictionary<string, string>? values = null,
        CancellationToken ct = default)
    {
        var path = Path.Combine(PromptsDir, $"{templateName}.md");
        if (!File.Exists(path))
            throw new FileNotFoundException($"Prompt template '{templateName}' not found at {path}", path);

        var template = await File.ReadAllTextAsync(path, ct);
        var rendered = ApplyValues(template, values);

        logger.LogDebug("Rendered prompt template {Template} ({Length} chars)", templateName, rendered.Length);
        return rendered;
    }

    /// <summary>Replaces every <c>{{key}}</c> token in <paramref name="template"/> with its value.</summary>
    internal static string ApplyValues(string template, IReadOnlyDictionary<string, string>? values)
    {
        if (values is null)
            return template;

        foreach (var (key, value) in values)
            template = template.Replace($"{{{{{key}}}}}", value);

        return template;
    }
}
