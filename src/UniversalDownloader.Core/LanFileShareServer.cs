using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QRCoder;

namespace UniversalDownloader.Core;

/// <summary>
/// Lightweight, zero-admin-privilege LAN HTTP file share server with QR code PNG generation
/// for instant 1-click PC-to-Android/mobile file transfers over local Wi-Fi.
/// </summary>
public sealed class LanFileShareServer : IDisposable
{
    private readonly string _filePath;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private int _downloadCount;
    private bool _disposed;

    public string FilePath => _filePath;
    public string FileName => Path.GetFileName(_filePath);
    public long FileSize { get; }
    public string LocalIp { get; }
    public int Port { get; }
    public string ShareUrl => $"http://{LocalIp}:{Port}";
    public int DownloadCount => Volatile.Read(ref _downloadCount);

    public event Action<int>? DownloadCountChanged;

    public LanFileShareServer(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("File to share was not found.", filePath);

        _filePath = filePath;
        FileSize = new FileInfo(filePath).Length;
        LocalIp = DetectLocalLanIp();

        _listener = new TcpListener(IPAddress.Any, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        _ = Task.Run(AcceptLoopAsync);
    }

    public static string DetectLocalLanIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 80);
            if (socket.LocalEndPoint is IPEndPoint ep)
                return ep.Address.ToString();
        }
        catch { }

        return "127.0.0.1";
    }

    public static byte[] GenerateQrPngBytes(string content, int pixelsPerModule = 10)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        using var pngQr = new PngByteQRCode(data);
        return pngQr.GetGraphic(pixelsPerModule);
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => HandleClientAsync(client));
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch { }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 15_000;
                client.SendTimeout = 60_000;

                await using var netStream = client.GetStream();
                using var reader = new StreamReader(netStream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync(_cts.Token);
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) return;

                var method = parts[0].ToUpperInvariant();
                var rawTarget = parts[1];
                var path = rawTarget.Split('?', 2)[0];

                string? rangeHeader = null;
                while (true)
                {
                    var line = await reader.ReadLineAsync(_cts.Token);
                    if (string.IsNullOrEmpty(line)) break;
                    if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        rangeHeader = line.Substring("Range:".Length).Trim();
                }

                if (method != "GET" && method != "HEAD")
                {
                    await WriteTextResponseAsync(netStream, "405 Method Not Allowed", "text/plain", "Method Not Allowed");
                    return;
                }

                if (path == "/" || path == "/index.html")
                {
                    await ServeLandingPageAsync(netStream, method == "HEAD");
                }
                else if (path == "/info")
                {
                    var infoJson = JsonSerializer.Serialize(new LanFileShareInfo
                    {
                        Filename = FileName,
                        Size = FileSize,
                        Mime = GuessMimeType(FileName),
                    }, DownloaderJsonContext.Default.LanFileShareInfo);
                    await WriteTextResponseAsync(netStream, "200 OK", "application/json; charset=utf-8", method == "HEAD" ? string.Empty : infoJson);
                }
                else if (path == "/download")
                {
                    await ServeFileAsync(netStream, asAttachment: true, rangeHeader: rangeHeader, headOnly: method == "HEAD");
                }
                else if (path == "/stream")
                {
                    await ServeFileAsync(netStream, asAttachment: false, rangeHeader: rangeHeader, headOnly: method == "HEAD");
                }
                else
                {
                    await WriteTextResponseAsync(netStream, "404 Not Found", "text/plain", "Not Found");
                }
            }
            catch { }
        }
    }

    private async Task ServeLandingPageAsync(Stream netStream, bool headOnly)
    {
        var mime = GuessMimeType(FileName);
        var encodedName = WebUtility.HtmlEncode(FileName);
        var sizeStr = PlatformUtils.FormatBytes(FileSize);

        string previewHtml = mime switch
        {
            var m when m.StartsWith("video/", StringComparison.OrdinalIgnoreCase) =>
                $"<video controls playsinline style=\"max-width:100%;border-radius:12px;margin:18px 0;\"><source src=\"/stream\" type=\"{mime}\"></video>",
            var m when m.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) =>
                $"<audio controls style=\"width:100%;margin:18px 0;\"><source src=\"/stream\" type=\"{mime}\"></audio>",
            var m when m.StartsWith("image/", StringComparison.OrdinalIgnoreCase) =>
                $"<img src=\"/stream\" style=\"max-width:100%;border-radius:12px;margin:18px 0;\" alt=\"{encodedName}\">",
            _ => string.Empty,
        };

        var html = $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<title>Download {{encodedName}}</title>
<style>
  body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; background: #0d1117; color: #e6edf3; display: flex; justify-content: center; align-items: center; min-height: 100vh; margin: 0; padding: 20px; box-sizing: border-box; }
  .card { background: #161b22; border: 1px solid #30363d; border-radius: 16px; padding: 26px; max-width: 480px; width: 100%; box-shadow: 0 16px 32px rgba(0,0,0,0.45); text-align: center; }
  h1 { font-size: 1.15rem; word-break: break-word; margin: 10px 0 8px 0; }
  .size { color: #8b949e; font-size: 0.9rem; margin-bottom: 16px; }
  .btn { display: flex; align-items: center; justify-content: center; gap: 8px; background: #4f46e5; color: #ffffff; text-decoration: none; font-weight: 700; font-size: 1.05rem; padding: 14px 20px; border-radius: 10px; }
  .hero-icon { width: 48px; height: 48px; margin: 0 auto 4px auto; display: block; color: #818cf8; }
  .btn svg { width: 20px; height: 20px; flex-shrink: 0; }
  .footer { margin-top: 20px; font-size: 0.78rem; color: #6e7681; }
</style>
</head>
<body>
<div class="card">
  <svg class="hero-icon" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M17,1H7A2,2 0 0,0 5,3V21A2,2 0 0,0 7,23H17A2,2 0 0,0 19,21V3A2,2 0 0,0 17,1M17,19H7V5H17V19M16,13H13V8H11V13H8L12,17L16,13Z"/></svg>
  <h1>{{encodedName}}</h1>
  <div class="size">File size: <strong>{{sizeStr}}</strong></div>
  {{previewHtml}}
  <a class="btn" href="/download" download="{{encodedName}}"><svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M5,20H19V18H5M19,9H15V3H9V9H5L12,16L19,9Z"/></svg><span>Download to Device</span></a>
  <div class="footer">Direct Local Wi-Fi Transfer • Universal Media Downloader</div>
</div>
</body>
</html>
""";
        await WriteTextResponseAsync(netStream, "200 OK", "text/html; charset=utf-8", headOnly ? string.Empty : html);
    }

    private async Task ServeFileAsync(Stream netStream, bool asAttachment, string? rangeHeader, bool headOnly)
    {
        if (!File.Exists(_filePath))
        {
            await WriteTextResponseAsync(netStream, "404 Not Found", "text/plain", "File not found");
            return;
        }

        var mime = GuessMimeType(FileName);
        var totalLength = new FileInfo(_filePath).Length;
        long start = 0;
        long end = totalLength - 1;
        bool isPartial = false;

        if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var spec = rangeHeader.Substring("bytes=".Length).Split(',')[0].Trim();
            var bounds = spec.Split('-', 2);
            if (bounds.Length == 2)
            {
                if (long.TryParse(bounds[0], out var parsedStart))
                    start = Math.Clamp(parsedStart, 0, Math.Max(0, totalLength - 1));
                if (long.TryParse(bounds[1], out var parsedEnd))
                    end = Math.Clamp(parsedEnd, start, Math.Max(0, totalLength - 1));
                isPartial = true;
            }
        }

        long contentLength = Math.Max(0, end - start + 1);
        var sb = new StringBuilder();
        sb.Append(isPartial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        sb.Append($"Content-Type: {mime}\r\n");
        sb.Append($"Content-Length: {contentLength}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (isPartial)
            sb.Append($"Content-Range: bytes {start}-{end}/{totalLength}\r\n");
        if (asAttachment)
        {
            var encodedFilename = Uri.EscapeDataString(FileName);
            sb.Append($"Content-Disposition: attachment; filename=\"{SanitizeHeaderFileName(FileName)}\"; filename*=UTF-8''{encodedFilename}\r\n");
        }
        sb.Append("Connection: close\r\n\r\n");

        var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await netStream.WriteAsync(headerBytes, _cts.Token);

        if (headOnly || contentLength == 0)
            return;

        await using var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 65536, useAsync: true);
        if (start > 0)
            fs.Seek(start, SeekOrigin.Begin);

        var buffer = new byte[65536];
        long remaining = contentLength;
        while (remaining > 0 && !_cts.IsCancellationRequested)
        {
            int toRead = (int)Math.Min(buffer.Length, remaining);
            int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), _cts.Token);
            if (read <= 0) break;
            await netStream.WriteAsync(buffer.AsMemory(0, read), _cts.Token);
            remaining -= read;
        }
        await netStream.FlushAsync(_cts.Token);

        if (asAttachment && remaining == 0)
        {
            var count = Interlocked.Increment(ref _downloadCount);
            DownloadCountChanged?.Invoke(count);
        }
    }

    private async Task WriteTextResponseAsync(Stream netStream, string status, string contentType, string body)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var headers = $"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(headers);
        await netStream.WriteAsync(headerBytes, _cts.Token);
        if (bodyBytes.Length > 0)
            await netStream.WriteAsync(bodyBytes, _cts.Token);
        await netStream.FlushAsync(_cts.Token);
    }

    private static string SanitizeHeaderFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
            sb.Append(ch >= 32 && ch < 127 && ch != '"' && ch != '\\' ? ch : '_');
        return sb.ToString();
    }

    private static string GuessMimeType(string filename)
    {
        return Path.GetExtension(filename).ToLowerInvariant() switch
        {
            ".mp4" or ".m4v" => "video/mp4",
            ".mkv" => "video/x-matroska",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".opus" => "audio/opus",
            ".flac" => "audio/flac",
            ".wav" => "audio/wav",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "application/octet-stream",
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        try { _cts.Dispose(); } catch { }
    }
}
