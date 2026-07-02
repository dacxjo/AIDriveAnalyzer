using AIDriveAnalyzer.Services;

namespace AIDriveAnalyzer.Tests;

public class PromptRenderingTests
{
    [Fact]
    public void ApplyValues_ReturnsTemplateUnchanged_WhenValuesNull()
    {
        const string template = "Hello {{name}}";
        Assert.Equal(template, FilePromptProvider.ApplyValues(template, null));
    }

    [Fact]
    public void ApplyValues_ReplacesAllTokens()
    {
        const string template = "File {{fileName}}: {{transcription}}";
        var values = new Dictionary<string, string>
        {
            ["fileName"] = "clip.mp3",
            ["transcription"] = "hola mundo"
        };

        Assert.Equal("File clip.mp3: hola mundo", FilePromptProvider.ApplyValues(template, values));
    }

    [Fact]
    public void ApplyValues_ReplacesEveryOccurrenceOfSameToken()
    {
        const string template = "{{x}}-{{x}}";
        var values = new Dictionary<string, string> { ["x"] = "1" };

        Assert.Equal("1-1", FilePromptProvider.ApplyValues(template, values));
    }

    [Fact]
    public void ApplyValues_LeavesUnknownTokensIntact()
    {
        const string template = "{{known}} {{unknown}}";
        var values = new Dictionary<string, string> { ["known"] = "ok" };

        Assert.Equal("ok {{unknown}}", FilePromptProvider.ApplyValues(template, values));
    }
}
