using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Veylit.Services;

/// <summary>
/// Lightweight async HTML title fetcher for Link Vault URLs.
/// Uses a shared HttpClient with a 3s timeout, reads only the head (~16-32 KB max, stopping
/// immediately on </title>), and fails silently offline.
/// </summary>
public static partial class LinkMetadataService
{
    private const int MaxHeadBytes = 32 * 1024;
    private const int MaxTitleLength = 28;

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 4
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(3)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.5");
        return client;
    }

    public static string ExtractDomain(Uri uri)
    {
        string host = uri.Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    public static string BuildMonogram(string domainOrName)
    {
        if (string.IsNullOrWhiteSpace(domainOrName)) return "LN";
        string stem = domainOrName.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? domainOrName;
        var letters = new string(stem.Where(char.IsLetterOrDigit).ToArray());
        return letters.Length >= 2 ? letters[..2].ToUpperInvariant() : (letters.Length == 1 ? letters.ToUpperInvariant() + "L" : "LN");
    }

    /// <summary>
    /// Builds an immediate readable temporary title from the URL path slug (e.g. "veylit-windows")
    /// instead of showing a raw domain whenever a meaningful path exists.
    /// </summary>
    public static string BuildTemporarySlugTitle(Uri uri)
    {
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = segments.Length - 1; i >= 0; i--)
        {
            string seg = Uri.UnescapeDataString(segments[i]).Trim();
            if (string.IsNullOrWhiteSpace(seg)) continue;

            // Strip common web extensions if present.
            seg = Regex.Replace(seg, @"\.(html?|php|aspx?)$", string.Empty, RegexOptions.IgnoreCase);
            if (seg.Length <= 1) continue;
            if (string.Equals(seg, "watch", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(seg, "index", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return TruncateTitle(seg);
        }

        string domain = ExtractDomain(uri);
        string hostStem = domain.Split('.')[0];
        if (!string.IsNullOrEmpty(hostStem))
        {
            hostStem = char.ToUpperInvariant(hostStem[0]) + hostStem[1..];
        }
        return TruncateTitle(string.IsNullOrEmpty(hostStem) ? domain : hostStem);
    }

    /// <summary>
    /// Fetches up to 16 KB of the target HTML page on a background thread and extracts the decoded title.
    /// Returns null silently on network errors, non-HTML responses, or timeouts.
    /// </summary>
    public static Task<string?> FetchPageTitleAsync(string url, CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            try
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    return null;
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(3));

                // YouTube places <title> ~800 KB deep after inline scripts; use tiny oEmbed JSON (<1 KB).
                if (IsYouTubeUrl(uri))
                {
                    string? ytTitle = await TryFetchYouTubeTitleAsync(uri, cts.Token).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(ytTitle))
                    {
                        return TruncateTitle(ytTitle);
                    }
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                using HttpResponseMessage response = await SharedHttpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                string? mediaType = response.Content.Headers.ContentType?.MediaType;
                if (!string.IsNullOrEmpty(mediaType) &&
                    !mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                await using Stream stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
                byte[] buffer = new byte[MaxHeadBytes];
                int totalRead = 0;

                while (totalRead < MaxHeadBytes)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(totalRead, MaxHeadBytes - totalRead), cts.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    totalRead += read;

                    // Stop early as soon as </title> appears in the buffered bytes.
                    string partial = Encoding.UTF8.GetString(buffer, 0, totalRead);
                    if (partial.Contains("</title>", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }

                if (totalRead == 0) return null;

                Encoding encoding = ResolveEncoding(response.Content.Headers.ContentType?.CharSet);
                string htmlHead = encoding.GetString(buffer, 0, totalRead);

                Match match = TitleTagRegex().Match(htmlHead);
                if (!match.Success) return null;

                string decoded = WebUtility.HtmlDecode(match.Groups[1].Value);
                string cleaned = WhitespaceRegex().Replace(decoded, " ").Trim();
                if (string.IsNullOrWhiteSpace(cleaned))
                {
                    return null;
                }

                return TruncateTitle(cleaned);
            }
            catch
            {
                return null;
            }
        }, cancellationToken);
    }

    public static string TruncateTitle(string title, int maxChars = MaxTitleLength)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;
        string normalized = WhitespaceRegex().Replace(title, " ").Trim();
        if (normalized.Length <= maxChars) return normalized;

        int cut = normalized.LastIndexOf(' ', maxChars - 1);
        if (cut >= maxChars / 2)
        {
            return normalized[..cut].TrimEnd(',', ';', '-', ':', '•', '|') + "…";
        }

        return normalized[..(maxChars - 1)].TrimEnd() + "…";
    }

    private static bool IsYouTubeUrl(Uri uri)
    {
        string host = ExtractDomain(uri);
        return (host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
                host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)) &&
               (uri.AbsolutePath.Contains("watch", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.Contains("shorts", StringComparison.OrdinalIgnoreCase) ||
                host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<string?> TryFetchYouTubeTitleAsync(Uri videoUri, CancellationToken ct)
    {
        try
        {
            string oembedUrl = $"https://www.youtube.com/oembed?url={Uri.EscapeDataString(videoUri.ToString())}&format=json";
            using HttpResponseMessage resp = await SharedHttpClient.GetAsync(oembedUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("title", out JsonElement titleProp))
            {
                return titleProp.GetString();
            }
        }
        catch
        {
            // Fall through silently.
        }
        return null;
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim('"', ' '));
            }
            catch
            {
                // Fall back to UTF-8.
            }
        }
        return Encoding.UTF8;
    }

    [GeneratedRegex(@"<title\b[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
