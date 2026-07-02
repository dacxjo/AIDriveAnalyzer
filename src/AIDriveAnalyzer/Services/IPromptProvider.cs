namespace AIDriveAnalyzer.Services;

/// <summary>
/// Loads prompt templates from disk and substitutes <c>{{placeholder}}</c> tokens.
/// Templates live as <c>.md</c> files under the Prompts directory so they can be edited
/// (and hot-reloaded) without recompiling the service.
/// </summary>
public interface IPromptProvider
{
    /// <summary>
    /// Renders the template named <paramref name="templateName"/> (without extension),
    /// replacing every <c>{{key}}</c> with the matching value.
    /// </summary>
    Task<string> RenderAsync(
        string templateName,
        IReadOnlyDictionary<string, string>? values = null,
        CancellationToken ct = default);
}
