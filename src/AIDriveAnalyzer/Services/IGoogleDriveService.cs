namespace AIDriveAnalyzer.Services;

public record DriveFile(string Id, string Name, string FolderId, string FolderName, string MimeType);

public record DriveFolder(string Id, string Name);

public interface IGoogleDriveService
{
    Task<IReadOnlyList<DriveFolder>> ListVisibleFoldersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<DriveFile>> GetMediaFilesAsync(CancellationToken ct = default);
    Task<string> DownloadFileAsync(string fileId, string destinationPath, CancellationToken ct = default);
    /// <summary>
    /// Writes the markdown result into <paramref name="folderId"/>. If <paramref name="existingFileId"/>
    /// is known (or a file with the same name already exists in the folder), its content is replaced
    /// in place instead of creating a duplicate. Returns the Drive file id of the result.
    /// </summary>
    Task<string> UploadMarkdownAsync(string folderId, string fileName, string content, string? existingFileId = null, CancellationToken ct = default);
}
