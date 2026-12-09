using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MoneyManagerPro.Data;

public sealed record GoogleDriveBackup(string Id, string Name, DateTime CreatedTime, long Size);

public sealed class GoogleDriveBackupService
{
    private const string RefreshTokenCredentialPrefix = "MoneyManagerPro.GoogleDrive.RefreshToken.";
    private const string DriveScope = "https://www.googleapis.com/auth/drive.appdata";
    private const string BackupPrefix = "MoneyManagerPro_Backup_";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(5) };
    private static readonly SemaphoreSlim SyncLock = new(1,1);
    private readonly Database _database;
    private readonly string _refreshTokenCredentialName;

    public GoogleDriveBackupService(Database database)
    {
        _database = database;
        var identity=SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(database.DatabasePath)));
        _refreshTokenCredentialName=RefreshTokenCredentialPrefix+Convert.ToHexString(identity);
    }

    public bool IsConnected => !string.IsNullOrWhiteSpace(RememberedLoginStore.LoadSecret(_refreshTokenCredentialName));

    public async Task ConnectAsync(string clientId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || !clientId.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Enter a valid Google OAuth Desktop App client ID ending in .apps.googleusercontent.com.");

        var verifier = CreateRandomString(64);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var state = CreateRandomString(32);
        using var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var port=((IPEndPoint)listener.LocalEndpoint).Port;
        var redirectUri = $"http://127.0.0.1:{port}/";

        var authorizationUrl = "https://accounts.google.com/o/oauth2/v2/auth?" + BuildQuery(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = DriveScope,
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state
        });

        Process.Start(new ProcessStartInfo { FileName = authorizationUrl, UseShellExecute = true });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var callback=await WaitForAuthorizationAsync(listener,new Uri(redirectUri),state,timeout.Token);
        var code=callback.Code;
        var error=callback.Error;

        if (!string.IsNullOrWhiteSpace(error))
            throw new InvalidOperationException($"Google authorization was not completed: {error}.");
        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Google returned an invalid authorization response. Please try connecting again.");

        using var response = await Client.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = redirectUri
        }), cancellationToken);
        using var json = await ReadJsonResponseAsync(response, cancellationToken);
        if (!json.RootElement.TryGetProperty("refresh_token", out var refreshTokenElement) || string.IsNullOrWhiteSpace(refreshTokenElement.GetString()))
            throw new InvalidOperationException("Google did not return a refresh token. Revoke this app's access in your Google Account and connect again.");

        RememberedLoginStore.SaveSecret(_refreshTokenCredentialName, refreshTokenElement.GetString()!);
    }

    public void Disconnect() => RememberedLoginStore.DeleteSecret(_refreshTokenCredentialName);

    public async Task<List<GoogleDriveBackup>> ListBackupsAsync(CancellationToken cancellationToken = default)
    {
        var accessToken = await GetAccessTokenAsync(cancellationToken);
        var query = BuildQuery(new Dictionary<string, string>
        {
            ["spaces"] = "appDataFolder",
            ["pageSize"] = "100",
            ["orderBy"] = "createdTime desc",
            ["fields"] = "files(id,name,createdTime,size)",
            ["q"] = $"'appDataFolder' in parents and name contains '{BackupPrefix}' and trashed = false"
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files?{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await Client.SendAsync(request, cancellationToken);
        using var json = await ReadJsonResponseAsync(response, cancellationToken);
        var backups = new List<GoogleDriveBackup>();
        if (!json.RootElement.TryGetProperty("files", out var files))
            return backups;
        foreach (var file in files.EnumerateArray())
        {
            long size=0;
            if(file.TryGetProperty("size",out var sizeElement))
            {
                var sizeText=sizeElement.ValueKind==JsonValueKind.String?sizeElement.GetString():sizeElement.GetRawText();
                long.TryParse(sizeText,out size);
            }
            var created=DateTime.MinValue;
            if(file.TryGetProperty("createdTime",out var createdElement)&&DateTime.TryParse(createdElement.GetString(),out var parsedDate))
                created=parsedDate.ToLocalTime();
            backups.Add(new GoogleDriveBackup(file.GetProperty("id").GetString()!, file.GetProperty("name").GetString()!, created, size));
        }
        return backups;
    }

    public async Task SyncAsync(int retentionCount, CancellationToken cancellationToken = default)
    {
        await SyncLock.WaitAsync(cancellationToken);
        try
        {
            retentionCount=Math.Clamp(retentionCount,1,100);
            _database.SavePreference("GoogleDriveLastAttemptUtc",DateTime.UtcNow.ToString("O"));
            var accessToken=await GetAccessTokenAsync(cancellationToken);
            var backupPath=Path.Combine(Path.GetTempPath(),$"{BackupPrefix}{Guid.NewGuid():N}.zip");
            try
            {
                await Task.Run(()=>_database.CreateBackup(backupPath),cancellationToken);
                var metadata=JsonSerializer.Serialize(new{name=$"{BackupPrefix}{DateTime.UtcNow:yyyyMMdd_HHmmss}Z.zip",parents=new[]{"appDataFolder"},mimeType="application/zip"});
                using var request=new HttpRequestMessage(HttpMethod.Post,"https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id,name,createdTime,size");
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",accessToken);
                var multipart=new MultipartContent("related",$"mmp_{Guid.NewGuid():N}");
                multipart.Add(new StringContent(metadata,Encoding.UTF8,"application/json"));
                var fileContent=new StreamContent(File.OpenRead(backupPath));
                fileContent.Headers.ContentType=new MediaTypeHeaderValue("application/zip");
                multipart.Add(fileContent);
                request.Content=multipart;
                using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellationToken);
                using var result=await ReadJsonResponseAsync(response,cancellationToken);

                var backups=await ListBackupsAsync(cancellationToken);
                foreach(var oldBackup in backups.OrderByDescending(x=>x.CreatedTime).Skip(retentionCount))
                    await DeleteBackupAsync(accessToken,oldBackup.Id,cancellationToken);

                _database.SavePreference("GoogleDriveLastSyncUtc",DateTime.UtcNow.ToString("O"));
                _database.SavePreference("GoogleDriveLastStatus",$"Last backup synced {DateTime.Now:g}. Retained {Math.Min(backups.Count,retentionCount)} backup(s).");
            }
            finally
            {
                if(File.Exists(backupPath))File.Delete(backupPath);
            }
        }
        finally{SyncLock.Release();}
    }

    public async Task<string> DownloadBackupAsync(string fileId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileId))
            throw new ArgumentException("Choose a Drive backup to restore.", nameof(fileId));
        var accessToken = await GetAccessTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}?alt=media");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            await ThrowApiErrorAsync(response, cancellationToken);
        var path = Path.Combine(Path.GetTempPath(), $"{BackupPrefix}restore_{Guid.NewGuid():N}.zip");
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            await source.CopyToAsync(target, cancellationToken);
            return path;
        }
        catch
        {
            if(File.Exists(path))File.Delete(path);
            throw;
        }
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var refreshToken = RememberedLoginStore.LoadSecret(_refreshTokenCredentialName);
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("Connect a Google Drive account before syncing or restoring.");
        var clientId = _database.GetPreference("GoogleDriveClientId", "");
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("Save your Google OAuth client ID before syncing or restoring.");
        using var response = await Client.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token"
        }), cancellationToken);
        using var json = await ReadJsonResponseAsync(response, cancellationToken);
        if (!json.RootElement.TryGetProperty("access_token", out var token) || string.IsNullOrWhiteSpace(token.GetString()))
            throw new InvalidOperationException("Google did not return an access token.");
        return token.GetString()!;
    }

    private static async Task DeleteBackupAsync(string accessToken, string fileId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await Client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
            await ThrowApiErrorAsync(response, cancellationToken);
    }

    private static async Task<JsonDocument> ReadJsonResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google Drive request failed ({(int)response.StatusCode}): {body}");
        return JsonDocument.Parse(body);
    }

    private static async Task ThrowApiErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new InvalidOperationException($"Google Drive request failed ({(int)response.StatusCode}): {body}");
    }

    private static async Task<(string? Code,string? Error)> WaitForAuthorizationAsync(TcpListener listener,Uri redirectUri,string expectedState,CancellationToken cancellationToken)
    {
        while(true)
        {
            using var client=await listener.AcceptTcpClientAsync(cancellationToken);
            await using var stream=client.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);
            var requestLine=await reader.ReadLineAsync(cancellationToken);
            string? header;
            while(!string.IsNullOrEmpty(header=await reader.ReadLineAsync(cancellationToken)))
            {
                if(header.Length>8192)throw new InvalidDataException("Google authorization response headers were too large.");
            }
            var parts=requestLine?.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(parts is null||parts.Length<2)
            {
                await WriteCallbackResponseAsync(stream,400,"Invalid authorization response.",cancellationToken);
                continue;
            }
            var callbackUri=new Uri(redirectUri,parts[1]);
            if(!string.Equals(GetQueryValue(callbackUri.Query,"state"),expectedState,StringComparison.Ordinal))
            {
                await WriteCallbackResponseAsync(stream,400,"Invalid authorization state. You can close this tab.",cancellationToken);
                continue;
            }
            await WriteCallbackResponseAsync(stream,200,"Google Drive authorization response received. You can return to Money Manager Pro.",cancellationToken);
            return(GetQueryValue(callbackUri.Query,"code"),GetQueryValue(callbackUri.Query,"error"));
        }
    }

    private static async Task WriteCallbackResponseAsync(Stream stream,int statusCode,string message,CancellationToken cancellationToken)
    {
        var body=Encoding.UTF8.GetBytes($"<!doctype html><meta charset=\"utf-8\"><title>Money Manager Pro</title><p>{WebUtility.HtmlEncode(message)}</p>");
        var status=statusCode==200?"OK":"Bad Request";
        var headers=Encoding.ASCII.GetBytes($"HTTP/1.1 {statusCode} {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers,cancellationToken);
        await stream.WriteAsync(body,cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static string? GetQueryValue(string query,string key)
    {
        foreach(var item in query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=item.Split('=',2);
            if(Uri.UnescapeDataString(pair[0])==key)
                return pair.Length==2?Uri.UnescapeDataString(pair[1].Replace('+',' ')):string.Empty;
        }
        return null;
    }

    private static string CreateRandomString(int byteCount) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(byteCount))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string BuildQuery(IEnumerable<KeyValuePair<string, string>> values) =>
        string.Join("&", values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
}
