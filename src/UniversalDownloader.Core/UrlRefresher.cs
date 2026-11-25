using System.Net.Http.Headers;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Core;

public class UrlProbeResult
{
    public bool IsValid { get; set; }
    public int StatusCode { get; set; }
    public long? ContentLength { get; set; }
    public bool AcceptsRanges { get; set; }
    public string? ContentType { get; set; }
    public string? ErrorMessage { get; set; }
}

public static class UrlRefresher
{
    private static readonly HttpClient HttpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        CheckCertificateRevocationList = false,
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static async Task<UrlProbeResult> ProbeNewUrlAsync(string newUrl, long? expectedSize = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newUrl) || !Uri.TryCreate(newUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return new UrlProbeResult { IsValid = false, ErrorMessage = "Invalid or malformed URL." };
        }

        try
        {
            using var headReq = new HttpRequestMessage(HttpMethod.Head, uri);
            headReq.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) UniversalDownloader/4.7.0");
            using var headResp = await HttpClient.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            if (headResp.IsSuccessStatusCode)
            {
                var cl = headResp.Content.Headers.ContentLength;
                var acceptsRanges = headResp.Headers.AcceptRanges.Contains("bytes");
                if (expectedSize.HasValue && expectedSize.Value > 0 && cl.HasValue && cl.Value > 0 && cl.Value != expectedSize.Value)
                {
                    return new UrlProbeResult
                    {
                        IsValid = false,
                        StatusCode = (int)headResp.StatusCode,
                        ContentLength = cl,
                        ErrorMessage = $"File size mismatch (expected {expectedSize} bytes, got {cl} bytes)."
                    };
                }

                return new UrlProbeResult
                {
                    IsValid = true,
                    StatusCode = (int)headResp.StatusCode,
                    ContentLength = cl,
                    AcceptsRanges = acceptsRanges,
                    ContentType = headResp.Content.Headers.ContentType?.MediaType
                };
            }
        }
        catch
        {
            // Fall back to Range probe
        }

        try
        {
            using var rangeReq = new HttpRequestMessage(HttpMethod.Get, uri);
            rangeReq.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) UniversalDownloader/4.7.0");
            rangeReq.Headers.Range = new RangeHeaderValue(0, 0);

            using var rangeResp = await HttpClient.SendAsync(rangeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (rangeResp.IsSuccessStatusCode || rangeResp.StatusCode == System.Net.HttpStatusCode.PartialContent)
            {
                long? totalLength = null;
                if (rangeResp.Content.Headers.ContentRange?.Length.HasValue == true)
                {
                    totalLength = rangeResp.Content.Headers.ContentRange.Length.Value;
                }

                if (expectedSize.HasValue && expectedSize.Value > 0 && totalLength.HasValue && totalLength.Value != expectedSize.Value)
                {
                    return new UrlProbeResult
                    {
                        IsValid = false,
                        StatusCode = (int)rangeResp.StatusCode,
                        ContentLength = totalLength,
                        ErrorMessage = $"File size mismatch (expected {expectedSize} bytes, got {totalLength} bytes)."
                    };
                }

                return new UrlProbeResult
                {
                    IsValid = true,
                    StatusCode = (int)rangeResp.StatusCode,
                    ContentLength = totalLength,
                    AcceptsRanges = true,
                    ContentType = rangeResp.Content.Headers.ContentType?.MediaType
                };
            }

            return new UrlProbeResult
            {
                IsValid = false,
                StatusCode = (int)rangeResp.StatusCode,
                ErrorMessage = $"Server returned HTTP {(int)rangeResp.StatusCode}."
            };
        }
        catch (Exception ex)
        {
            return new UrlProbeResult
            {
                IsValid = false,
                ErrorMessage = $"Connection failed: {ex.Message}"
            };
        }
    }

    public static bool UpdateQueueItemUrl(QueueItemModel item, string newUrl)
    {
        if (item == null || string.IsNullOrWhiteSpace(newUrl)) return false;
        item.Url = newUrl.Trim();
        item.Status = QueueItemStatus.Queued;
        item.StatusDetail = "Address refreshed - ready to resume";
        return true;
    }
}
