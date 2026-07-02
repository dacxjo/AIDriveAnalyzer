using System.Net;
using AIDriveAnalyzer.Configuration;
using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Upload;
using Microsoft.Extensions.Options;

namespace AIDriveAnalyzer.Services;

public class GoogleDriveService : IGoogleDriveService
{
    private const string Mp3Mime = "audio/mpeg";
    private const string Mp4Mime = "video/mp4";

    // Google Drive query strings wrap values in single quotes; a literal backslash or single quote
    // in a value (e.g. a folder/file name) must be escaped or it breaks — or alters — the query.
    internal static string EscapeQueryValue(string value) =>
        value.Replace("\\", "\\\\").Replace("'", "\\'");

    // Shows enough of the client id to recognise it (and spot a placeholder / wrong value) without
    // dumping the full credential into the logs.
    private static string Mask(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "(empty)";
        if (value.Length <= 12)
            return "***";

        // Clamp the suffix so short values never index before the prefix (avoids out-of-range).
        var suffixLen = Math.Min(18, value.Length - 6);
        return $"{value[..6]}…{value[^suffixLen..]}";
    }

    private readonly GoogleDriveSettings _settings;
    private readonly ILogger<GoogleDriveService> _logger;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private DriveService? _drive;

    public GoogleDriveService(IOptions<AppSettings> options, ILogger<GoogleDriveService> logger)
    {
        _settings = options.Value.GoogleDrive;
        _logger = logger;
    }

    /// <summary>
    /// Builds an authenticated <see cref="DriveService"/> from a pre-generated OAuth refresh token.
    /// The refresh token is minted once, out-of-band (see docs/GUIA-COMPLETA.md); at runtime the
    /// service only exchanges it for short-lived access tokens — there is no browser or consent flow,
    /// so it runs fully headless. The app acts as the user who granted consent, writing to that user's
    /// own Drive (which has quota), so no Shared Drive or admin delegation is required.
    /// </summary>
    private async Task<DriveService> GetDriveAsync(CancellationToken ct)
    {
        if (_drive is not null)
            return _drive;

        await _initGate.WaitAsync(ct);
        try
        {
            if (_drive is not null)
                return _drive;

            _logger.LogInformation(
                "Initializing Drive OAuth (clientId={ClientId}, secret set={HasSecret}, refresh token set={HasToken})",
                Mask(_settings.OAuthClientId),
                !string.IsNullOrWhiteSpace(_settings.OAuthClientSecret),
                !string.IsNullOrWhiteSpace(_settings.OAuthRefreshToken));

            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _settings.OAuthClientId,
                    ClientSecret = _settings.OAuthClientSecret
                },
                Scopes = [DriveService.Scope.Drive]
            });

            // UserCredential refreshes the access token from the refresh token on demand and caches it.
            var token = new TokenResponse { RefreshToken = _settings.OAuthRefreshToken };
            var credential = new UserCredential(flow, _settings.OAuthUser, token);

            _drive = new DriveService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "AIDriveAnalyzer"
            });

            _logger.LogInformation("Google Drive authorized via OAuth refresh token (headless, no interactive flow)");
            return _drive;
        }
        finally
        {
            _initGate.Release();
        }
    }

    public async Task<IReadOnlyList<DriveFolder>> ListVisibleFoldersAsync(CancellationToken ct = default)
    {
        var drive = await GetDriveAsync(ct);
        var folders = new List<DriveFolder>();
        string? pageToken = null;

        do
        {
            var request = drive.Files.List();
            request.Q = "mimeType = 'application/vnd.google-apps.folder' and trashed = false";
            request.Fields = "nextPageToken, files(id, name)";
            request.PageSize = 100;
            request.PageToken = pageToken;
            request.SupportsAllDrives = true;
            request.IncludeItemsFromAllDrives = true;

            var response = await request.ExecuteAsync(ct);
            if (response.Files != null)
                folders.AddRange(response.Files.Select(f => new DriveFolder(f.Id, f.Name)));

            pageToken = response.NextPageToken;
        } while (pageToken != null);

        _logger.LogInformation("Authorized account can see {Count} folder(s)", folders.Count);
        return folders;
    }

    public async Task<IReadOnlyList<DriveFile>> GetMediaFilesAsync(CancellationToken ct = default)
    {
        var rootId = await GetRootFolderIdAsync(ct);
        if (rootId is null)
        {
            _logger.LogWarning("Root folder '{Name}' not found in Drive", _settings.RootFolderName);
            return [];
        }

        var results = new List<DriveFile>();
        await CollectMediaRecursiveAsync(rootId, _settings.RootFolderName, results, ct);
        _logger.LogInformation("Found {Count} media files across the '{Root}' folder tree", results.Count, _settings.RootFolderName);
        return results;
    }

    private async Task CollectMediaRecursiveAsync(string folderId, string folderName, List<DriveFile> results, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var media = await ListMediaInFolderAsync(folderId, folderName, ct);
        results.AddRange(media);

        var subfolders = await ListSubfoldersAsync(folderId, ct);
        foreach (var (subId, subName) in subfolders)
        {
            await CollectMediaRecursiveAsync(subId, subName, results, ct);
        }
    }

    public async Task<string> DownloadFileAsync(string fileId, string destinationPath, CancellationToken ct = default)
    {
        var drive = await GetDriveAsync(ct);
        var request = drive.Files.Get(fileId);
        request.SupportsAllDrives = true;
        await using var stream = new FileStream(
            destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true);
        await request.DownloadAsync(stream, ct);
        _logger.LogDebug("Downloaded file {FileId} to {Path}", fileId, destinationPath);
        return destinationPath;
    }

    public async Task<string> UploadMarkdownAsync(
        string folderId, string fileName, string content, string? existingFileId = null, CancellationToken ct = default)
    {
        var drive = await GetDriveAsync(ct);
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);

        // Prefer the id we recorded from a previous run; otherwise look for a leftover file with
        // the same name in the target folder (e.g. left behind by a run that crashed after upload).
        // Either way we replace it in place so retries never pile up duplicate .analysis.md files.
        var targetId = existingFileId ?? await FindFileIdByNameAsync(drive, folderId, fileName, ct);

        if (targetId is not null)
        {
            try
            {
                return await UpdateContentAsync(drive, targetId, fileName, bytes, ct);
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
            {
                // The recorded file was deleted/trashed out from under us — fall through and recreate.
                _logger.LogWarning("Existing result file {FileId} not found; creating a fresh one", targetId);
            }
        }

        return await CreateContentAsync(drive, folderId, fileName, bytes, ct);
    }

    private async Task<string?> FindFileIdByNameAsync(DriveService drive, string folderId, string fileName, CancellationToken ct)
    {
        var request = drive.Files.List();
        request.Q = $"name = '{EscapeQueryValue(fileName)}' and '{EscapeQueryValue(folderId)}' in parents and trashed = false";
        request.Fields = "files(id)";
        request.PageSize = 1;
        request.SupportsAllDrives = true;
        request.IncludeItemsFromAllDrives = true;

        var response = await request.ExecuteAsync(ct);
        return response.Files?.FirstOrDefault()?.Id;
    }

    private async Task<string> UpdateContentAsync(DriveService drive, string fileId, string fileName, byte[] bytes, CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes);
        // Empty metadata: we only replace the content, keeping the existing name/parents.
        var request = drive.Files.Update(new Google.Apis.Drive.v3.Data.File(), fileId, stream, "text/markdown");
        request.Fields = "id";
        request.SupportsAllDrives = true;
        var progress = await request.UploadAsync(ct);

        if (progress.Status != UploadStatus.Completed)
            throw new InvalidOperationException(
                $"Drive update of '{fileName}' (fileId {fileId}) did not complete (status: {progress.Status})",
                progress.Exception);

        _logger.LogInformation("Updated result {FileName} in place (fileId={FileId})", fileName, fileId);
        return fileId;
    }

    private async Task<string> CreateContentAsync(DriveService drive, string folderId, string fileName, byte[] bytes, CancellationToken ct)
    {
        var metadata = new Google.Apis.Drive.v3.Data.File
        {
            Name = fileName,
            Parents = [folderId],
            MimeType = "text/markdown"
        };

        using var stream = new MemoryStream(bytes);
        var request = drive.Files.Create(metadata, stream, "text/markdown");
        request.Fields = "id";
        request.SupportsAllDrives = true;
        var progress = await request.UploadAsync(ct);

        if (progress.Status != UploadStatus.Completed)
            throw new InvalidOperationException(
                $"Drive upload of '{fileName}' to folder {folderId} did not complete (status: {progress.Status})",
                progress.Exception);

        var uploaded = request.ResponseBody
                       ?? throw new InvalidOperationException(
                           $"Drive upload of '{fileName}' to folder {folderId} returned no file metadata");

        _logger.LogInformation("Uploaded result {FileName} to folder {FolderId} (fileId={FileId})", fileName, folderId, uploaded.Id);
        return uploaded.Id;
    }

    private async Task<string?> GetRootFolderIdAsync(CancellationToken ct)
    {
        var drive = await GetDriveAsync(ct);
        var request = drive.Files.List();
        request.Q = $"name = '{EscapeQueryValue(_settings.RootFolderName)}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
        request.Fields = "files(id, name)";
        request.PageSize = 1;
        request.SupportsAllDrives = true;
        request.IncludeItemsFromAllDrives = true;

        var response = await request.ExecuteAsync(ct);
        return response.Files?.FirstOrDefault()?.Id;
    }

    private async Task<List<(string Id, string Name)>> ListSubfoldersAsync(string parentId, CancellationToken ct)
    {
        var drive = await GetDriveAsync(ct);
        var folders = new List<(string, string)>();
        string? pageToken = null;

        do
        {
            var request = drive.Files.List();
            request.Q = $"'{EscapeQueryValue(parentId)}' in parents and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
            request.Fields = "nextPageToken, files(id, name)";
            request.PageSize = 100;
            request.PageToken = pageToken;
            request.SupportsAllDrives = true;
            request.IncludeItemsFromAllDrives = true;

            var response = await request.ExecuteAsync(ct);
            if (response.Files != null)
                folders.AddRange(response.Files.Select(f => (f.Id, f.Name)));

            pageToken = response.NextPageToken;
        } while (pageToken != null);

        return folders;
    }

    private async Task<List<DriveFile>> ListMediaInFolderAsync(string folderId, string folderName, CancellationToken ct)
    {
        var drive = await GetDriveAsync(ct);
        var files = new List<DriveFile>();
        string? pageToken = null;

        do
        {
            var request = drive.Files.List();
            request.Q = $"'{EscapeQueryValue(folderId)}' in parents and (mimeType = '{Mp3Mime}' or mimeType = '{Mp4Mime}') and trashed = false";
            request.Fields = "nextPageToken, files(id, name, mimeType)";
            request.PageSize = 100;
            request.PageToken = pageToken;
            request.SupportsAllDrives = true;
            request.IncludeItemsFromAllDrives = true;

            var response = await request.ExecuteAsync(ct);
            if (response.Files != null)
            {
                files.AddRange(response.Files.Select(f => new DriveFile(f.Id, f.Name, folderId, folderName, f.MimeType)));
            }

            pageToken = response.NextPageToken;
        } while (pageToken != null);

        return files;
    }
}
