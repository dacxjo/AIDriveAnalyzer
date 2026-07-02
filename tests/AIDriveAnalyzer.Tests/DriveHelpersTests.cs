using AIDriveAnalyzer.Models;
using AIDriveAnalyzer.Services;

namespace AIDriveAnalyzer.Tests;

public class DriveQueryEscapingTests
{
    [Fact]
    public void EscapesSingleQuotes()
    {
        Assert.Equal("O\\'Brien", GoogleDriveService.EscapeQueryValue("O'Brien"));
    }

    [Fact]
    public void EscapesBackslashesBeforeQuotes()
    {
        // Backslash must be doubled first so the quote escape is not corrupted.
        Assert.Equal("a\\\\b\\'c", GoogleDriveService.EscapeQueryValue("a\\b'c"));
    }

    [Fact]
    public void LeavesPlainValuesUnchanged()
    {
        Assert.Equal("Analisis 2026", GoogleDriveService.EscapeQueryValue("Analisis 2026"));
    }
}

public class ResolveFileTypeTests
{
    private static DriveFile File(string name, string mime) => new("id", name, "folder", "Folder", mime);

    [Theory]
    [InlineData("clip.mp4", "video/mp4")]
    [InlineData("CLIP.MP4", "application/octet-stream")]
    [InlineData("clip.mp4", "application/octet-stream")]
    public void DetectsVideo(string name, string mime)
    {
        Assert.Equal(FileType.Mp4, DriveAnalyzerOrchestrator.ResolveFileType(File(name, mime)));
    }

    [Theory]
    [InlineData("song.mp3", "audio/mpeg")]
    [InlineData("SONG.MP3", "application/octet-stream")]
    public void DetectsAudio(string name, string mime)
    {
        Assert.Equal(FileType.Mp3, DriveAnalyzerOrchestrator.ResolveFileType(File(name, mime)));
    }

    [Fact]
    public void ThrowsForUnsupportedType()
    {
        Assert.Throws<NotSupportedException>(
            () => DriveAnalyzerOrchestrator.ResolveFileType(File("doc.pdf", "application/pdf")));
    }
}

public class TranscriptionMimeTests
{
    [Theory]
    [InlineData("a.mp3", "audio/mpeg")]
    [InlineData("a.MP3", "audio/mpeg")]
    [InlineData("a.mp4", "video/mp4")]
    [InlineData("a.wav", "audio/wav")]
    [InlineData("a.m4a", "audio/mp4")]
    [InlineData("a.bin", "application/octet-stream")]
    public void MapsExtensionToMime(string path, string expected)
    {
        Assert.Equal(expected, OpenAiTranscriptionService.GetMimeType(path));
    }
}
