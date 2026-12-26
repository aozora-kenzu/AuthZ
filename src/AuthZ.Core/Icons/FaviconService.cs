using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.RegularExpressions;
using AuthZ.Core.Models;
using AuthZ.Core.Storage;

namespace AuthZ.Core.Icons;

// Layanan pengambil favicon via Google Favicon Grabber (dengan cache lokal portabel di data/icons/)
// serta penyimpanan custom local icon per akun di data/icons/custom/.
public sealed partial class FaviconService
{
    public const string GoogleFaviconEndpointTemplate = "https://www.google.com/s2/favicons?domain={0}&sz=64";
    private const int MaxFaviconBytes = 512 * 1024;
    private const int MaxCustomIconBytes = 2 * 1024 * 1024;
    private const int CustomIconMaxDimension = 128;

    private static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromMinutes(15);

    private static readonly Dictionary<string, string> KnownServiceDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        // Dev, Cloud & Infrastructure
        ["github"] = "github.com",
        ["gitlab"] = "gitlab.com",
        ["bitbucket"] = "bitbucket.org",
        ["cloudflare"] = "cloudflare.com",
        ["aws"] = "aws.amazon.com",
        ["amazon web services"] = "aws.amazon.com",
        ["amazon"] = "amazon.com",
        ["azure"] = "azure.microsoft.com",
        ["microsoft"] = "microsoft.com",
        ["microsoft 365"] = "microsoft.com",
        ["office 365"] = "microsoft.com",
        ["outlook"] = "outlook.live.com",
        ["google"] = "google.com",
        ["gmail"] = "mail.google.com",
        ["google cloud"] = "cloud.google.com",
        ["gcp"] = "cloud.google.com",
        ["firebase"] = "firebase.google.com",
        ["docker"] = "docker.com",
        ["docker hub"] = "hub.docker.com",
        ["digitalocean"] = "digitalocean.com",
        ["vercel"] = "vercel.com",
        ["netlify"] = "netlify.com",
        ["heroku"] = "heroku.com",
        ["railway"] = "railway.app",
        ["render"] = "render.com",
        ["fly"] = "fly.io",
        ["fly.io"] = "fly.io",
        ["linode"] = "linode.com",
        ["akamai"] = "akamai.com",
        ["vultr"] = "vultr.com",
        ["hetzner"] = "hetzner.com",
        ["ovh"] = "ovhcloud.com",
        ["ovhcloud"] = "ovhcloud.com",
        ["oracle"] = "oracle.com",
        ["oracle cloud"] = "cloud.oracle.com",
        ["supabase"] = "supabase.com",
        ["mongodb"] = "mongodb.com",
        ["planetscale"] = "planetscale.com",
        ["neon"] = "neon.tech",
        ["redis"] = "redis.io",
        ["sentry"] = "sentry.io",
        ["datadog"] = "datadoghq.com",
        ["grafana"] = "grafana.com",
        ["tailscale"] = "tailscale.com",
        ["zerotier"] = "zerotier.com",
        ["npm"] = "npmjs.com",
        ["npmjs"] = "npmjs.com",
        ["pypi"] = "pypi.org",
        ["nuget"] = "nuget.org",
        ["crates"] = "crates.io",
        ["namecheap"] = "namecheap.com",
        ["godaddy"] = "godaddy.com",
        ["porkbun"] = "porkbun.com",
        ["gandi"] = "gandi.net",
        ["cpanel"] = "cpanel.net",
        ["plesk"] = "plesk.com",
        ["hostinger"] = "hostinger.com",
        ["niagahoster"] = "niagahoster.co.id",
        ["idcloudhost"] = "idcloudhost.com",
        ["biznetgio"] = "biznetgio.com",

        // AI & Productivity
        ["openai"] = "openai.com",
        ["chatgpt"] = "chatgpt.com",
        ["anthropic"] = "anthropic.com",
        ["claude"] = "claude.ai",
        ["huggingface"] = "huggingface.co",
        ["hugging face"] = "huggingface.co",
        ["notion"] = "notion.so",
        ["figma"] = "figma.com",
        ["linear"] = "linear.app",
        ["atlassian"] = "atlassian.com",
        ["jira"] = "atlassian.com",
        ["trello"] = "trello.com",
        ["slack"] = "slack.com",
        ["zoom"] = "zoom.us",
        ["dropbox"] = "dropbox.com",
        ["mega"] = "mega.io",
        ["evernote"] = "evernote.com",
        ["obsidian"] = "obsidian.md",
        ["canva"] = "canva.com",
        ["adobe"] = "adobe.com",

        // Security, Email & Privacy
        ["proton"] = "proton.me",
        ["proton mail"] = "proton.me",
        ["protonmail"] = "proton.me",
        ["protonvpn"] = "protonvpn.com",
        ["bitwarden"] = "bitwarden.com",
        ["1password"] = "1password.com",
        ["dashlane"] = "dashlane.com",
        ["lastpass"] = "lastpass.com",
        ["nordvpn"] = "nordvpn.com",
        ["mullvad"] = "mullvad.net",
        ["tutanota"] = "tuta.com",
        ["tuta"] = "tuta.com",
        ["fastmail"] = "fastmail.com",
        ["zoho"] = "zoho.com",
        ["yahoo"] = "yahoo.com",
        ["apple"] = "apple.com",
        ["icloud"] = "icloud.com",

        // Social, Communication & Gaming
        ["discord"] = "discord.com",
        ["telegram"] = "telegram.org",
        ["whatsapp"] = "whatsapp.com",
        ["facebook"] = "facebook.com",
        ["meta"] = "meta.com",
        ["instagram"] = "instagram.com",
        ["twitter"] = "x.com",
        ["x"] = "x.com",
        ["reddit"] = "reddit.com",
        ["linkedin"] = "linkedin.com",
        ["tiktok"] = "tiktok.com",
        ["youtube"] = "youtube.com",
        ["twitch"] = "twitch.tv",
        ["steam"] = "steampowered.com",
        ["epic games"] = "epicgames.com",
        ["epicgames"] = "epicgames.com",
        ["ubisoft"] = "ubisoft.com",
        ["ea"] = "ea.com",
        ["electronic arts"] = "ea.com",
        ["blizzard"] = "blizzard.com",
        ["battle.net"] = "battle.net",
        ["riot games"] = "riotgames.com",
        ["playstation"] = "playstation.com",
        ["sony"] = "sony.com",
        ["xbox"] = "xbox.com",
        ["nintendo"] = "nintendo.com",
        ["roblox"] = "roblox.com",
        ["minecraft"] = "minecraft.net",

        // Finance, Crypto & Commerce
        ["stripe"] = "stripe.com",
        ["paypal"] = "paypal.com",
        ["wise"] = "wise.com",
        ["payoneer"] = "payoneer.com",
        ["binance"] = "binance.com",
        ["coinbase"] = "coinbase.com",
        ["kraken"] = "kraken.com",
        ["bybit"] = "bybit.com",
        ["okx"] = "okx.com",
        ["kucoin"] = "kucoin.com",
        ["indodax"] = "indodax.com",
        ["tokocrypto"] = "tokocrypto.com",
        ["pintu"] = "pintu.co.id",
        ["shopify"] = "shopify.com",
        ["wordpress"] = "wordpress.com",
        ["ebay"] = "ebay.com",
        ["shopee"] = "shopee.co.id",
        ["tokopedia"] = "tokopedia.com",
        ["bukalapak"] = "bukalapak.com",
        ["blibli"] = "blibli.com",
        ["gojek"] = "gojek.com",
        ["grab"] = "grab.com",
        ["bca"] = "bca.co.id",
        ["mandiri"] = "bankmandiri.co.id",
        ["bri"] = "bri.co.id",
        ["bni"] = "bni.co.id"
    };

    private static readonly (string Prefix, string Domain)[] PrefixServiceDomains =
    [
        ("github", "github.com"),
        ("gitlab", "gitlab.com"),
        ("cloudflare", "cloudflare.com"),
        ("aws", "aws.amazon.com"),
        ("amazon", "amazon.com"),
        ("google", "google.com"),
        ("microsoft", "microsoft.com"),
        ("azure", "azure.microsoft.com"),
        ("proton", "proton.me"),
        ("discord", "discord.com"),
        ("stripe", "stripe.com"),
        ("paypal", "paypal.com"),
        ("binance", "binance.com"),
        ("coinbase", "coinbase.com"),
        ("bitwarden", "bitwarden.com"),
        ("atlassian", "atlassian.com"),
        ("digitalocean", "digitalocean.com"),
        ("openai", "openai.com"),
        ("anthropic", "anthropic.com"),
        ("oracle", "oracle.com"),
        ("apple", "apple.com"),
        ("steam", "steampowered.com"),
        ("epic", "epicgames.com"),
        ("twitch", "twitch.tv"),
        ("reddit", "reddit.com"),
        ("linkedin", "linkedin.com"),
        ("facebook", "facebook.com"),
        ("instagram", "instagram.com"),
        ("shopee", "shopee.co.id"),
        ("tokopedia", "tokopedia.com")
    ];

    private readonly HttpClient _http;
    private readonly PortablePaths _paths;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _negativeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<byte[]?>> _inFlight = new(StringComparer.OrdinalIgnoreCase);

    public FaviconService(HttpClient httpClient, PortablePaths paths)
    {
        _http = httpClient;
        _paths = paths;
    }

    public static string? NormalizeDomain(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var value = raw.Trim();

        // Hilangkan skema URL atau path/query jika user menempelkan URL lengkap
        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var parsedUri) && !string.IsNullOrWhiteSpace(parsedUri.Host))
            {
                value = parsedUri.Host;
            }
            else
            {
                return null;
            }
        }
        else
        {
            var slashIdx = value.IndexOfAny(['/', '?', '#']);
            if (slashIdx >= 0)
            {
                value = value[..slashIdx];
            }

            // Jika format email (user@domain.com), ambil bagian host
            var atIdx = value.LastIndexOf('@');
            if (atIdx >= 0)
            {
                value = value[(atIdx + 1)..];
            }

            var colonIdx = value.IndexOf(':');
            if (colonIdx >= 0)
            {
                value = value[..colonIdx];
            }
        }

        value = value.Trim().Trim('.').ToLowerInvariant();
        if (value.StartsWith("www.", StringComparison.Ordinal) && value.Length > 4 && value[4..].Contains('.'))
        {
            value = value[4..];
        }

        if (value.Length < 3 || value.Length > 253 || !value.Contains('.'))
        {
            return null;
        }

        if (!SafeDomainRegex().IsMatch(value))
        {
            return null;
        }

        var labels = value.Split('.');
        if (labels.Length < 2 || labels[^1].Length < 2)
        {
            return null;
        }

        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63 || label.StartsWith('-') || label.EndsWith('-'))
            {
                return null;
            }
        }

        return value;
    }

    public static string? ResolveDomain(OtpAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return ResolveDomain(account.WebsiteDomain, account.Issuer);
    }

    public static string? ResolveDomain(string? websiteDomain, string? issuer)
    {
        // Prioritas 1: Field Domain / Website eksplisit dari akun
        var explicitDomain = NormalizeDomain(websiteDomain);
        if (explicitDomain is not null)
        {
            return explicitDomain;
        }

        if (string.IsNullOrWhiteSpace(issuer))
        {
            return null;
        }

        var trimmedIssuer = issuer.Trim();

        // Prioritas 2: Issuer sudah berupa domain (mengandung titik)
        if (trimmedIssuer.Contains('.'))
        {
            var issuerDomain = NormalizeDomain(trimmedIssuer);
            if (issuerDomain is not null)
            {
                return issuerDomain;
            }
        }

        // Prioritas 3: Kamus mapping bawaan (exact match)
        var cleaned = MultiSpaceRegex().Replace(trimmedIssuer, " ").Trim();
        if (KnownServiceDomains.TryGetValue(cleaned, out var mapped))
        {
            return mapped;
        }

        // Cek prefix kata pertama pada issuer multi-kata (mis. "AWS Root" -> aws.amazon.com, "GitHub Enterprise" -> github.com)
        foreach (var (prefix, domain) in PrefixServiceDomains)
        {
            if (cleaned.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase) ||
                cleaned.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase) ||
                cleaned.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase) ||
                cleaned.StartsWith(prefix + ":", StringComparison.OrdinalIgnoreCase))
            {
                return domain;
            }
        }

        // Prioritas 4: Heuristik aman khusus nama brand satu kata alfanumerik (bukan label generik multi-kata)
        if (SingleBrandTokenRegex().IsMatch(cleaned))
        {
            var token = cleaned.ToLowerInvariant();
            if (token is not ("localhost" or "local" or "untitled" or "test" or "demo" or "personal" or "work" or "general" or "admin" or "root"))
            {
                return $"{token}.com";
            }
        }

        return null;
    }

    public byte[]? TryLoadCachedFaviconBytes(string domain)
    {
        var normalized = NormalizeDomain(domain);
        if (normalized is null)
        {
            return null;
        }

        var path = _paths.GetCachedFaviconPath(normalized);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            return IsValidImagePayload(bytes) ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    public Task<byte[]?> GetOrFetchFaviconAsync(
        string domain,
        bool allowNetwork,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeDomain(domain);
        if (normalized is null)
        {
            return Task.FromResult<byte[]?>(null);
        }

        if (!forceRefresh)
        {
            var cached = TryLoadCachedFaviconBytes(normalized);
            if (cached is not null)
            {
                return Task.FromResult<byte[]?>(cached);
            }
        }

        if (!allowNetwork)
        {
            return Task.FromResult<byte[]?>(null);
        }

        if (!forceRefresh &&
            _negativeCache.TryGetValue(normalized, out var failedAt) &&
            DateTimeOffset.UtcNow - failedAt < NegativeCacheDuration)
        {
            return Task.FromResult<byte[]?>(null);
        }

        if (forceRefresh)
        {
            _negativeCache.TryRemove(normalized, out _);
        }

        var inflightKey = forceRefresh ? $"refresh:{normalized}" : normalized;
        var task = _inFlight.GetOrAdd(inflightKey, _ => FetchAndCacheCoreAsync(normalized, cancellationToken));
        return AwaitAndCleanupAsync(inflightKey, task);
    }

    private async Task<byte[]?> AwaitAndCleanupAsync(string key, Task<byte[]?> task)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(key, out _);
        }
    }

    private async Task<byte[]?> FetchAndCacheCoreAsync(string normalizedDomain, CancellationToken cancellationToken)
    {
        try
        {
            var url = string.Format(GoogleFaviconEndpointTemplate, Uri.EscapeDataString(normalizedDomain));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "AuthZ-Portable-Authenticator/1.0");

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            // Google Favicon API mengembalikan HTTP 404 (dengan ikon bola dunia default) jika domain tidak punya favicon.
            if (!resp.IsSuccessStatusCode)
            {
                _negativeCache[normalizedDomain] = DateTimeOffset.UtcNow;
                return null;
            }

            var mediaType = resp.Content.Headers.ContentType?.MediaType;
            if (!string.IsNullOrWhiteSpace(mediaType) &&
                !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
            {
                _negativeCache[normalizedDomain] = DateTimeOffset.UtcNow;
                return null;
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length < 32 || bytes.Length > MaxFaviconBytes || !IsValidImagePayload(bytes))
            {
                _negativeCache[normalizedDomain] = DateTimeOffset.UtcNow;
                return null;
            }

            _paths.EnsureDirectories();
            var targetPath = _paths.GetCachedFaviconPath(normalizedDomain);
            WriteBytesAtomic(targetPath, bytes);
            _negativeCache.TryRemove(normalizedDomain, out _);
            return bytes;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            _negativeCache[normalizedDomain] = DateTimeOffset.UtcNow;
            return null;
        }
    }

    public string SaveCustomIconFromFile(string accountId, string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(accountId))
        {
            throw new ArgumentException("Account ID is required.", nameof(accountId));
        }

        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("Selected icon image file was not found.", sourceFilePath);
        }

        var rawBytes = File.ReadAllBytes(sourceFilePath);
        if (rawBytes.Length == 0 || rawBytes.Length > MaxCustomIconBytes)
        {
            throw new InvalidDataException("Icon file must be smaller than 2 MB.");
        }

        var safeId = SafeFileTokenRegex().Replace(accountId, string.Empty);
        if (string.IsNullOrWhiteSpace(safeId))
        {
            safeId = Guid.NewGuid().ToString("N");
        }

        byte[] outputBytes;
        string extension = ".png";

        // Coba konversi & resize proporsional ke PNG max 128x128 agar ringan dan portabel
        if (TryConvertAndResizeToPng(rawBytes, CustomIconMaxDimension, out var pngBytes))
        {
            outputBytes = pngBytes;
        }
        else if (IsValidImagePayload(rawBytes))
        {
            // Fallback untuk format modern (mis. WEBP) yang dibaca langsung oleh Skia/Avalonia
            outputBytes = rawBytes;
            var srcExt = Path.GetExtension(sourceFilePath).ToLowerInvariant();
            extension = srcExt is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" or ".ico"
                ? srcExt
                : ".img";
        }
        else
        {
            throw new InvalidDataException("Unsupported or corrupted image format.");
        }

        _paths.EnsureDirectories();
        var fileName = $"{safeId}{extension}";
        var targetPath = _paths.GetCustomIconPath(fileName);
        WriteBytesAtomic(targetPath, outputBytes);
        return fileName;
    }

    public byte[]? TryLoadCustomIconBytes(string? customIconFileName)
    {
        if (string.IsNullOrWhiteSpace(customIconFileName))
        {
            return null;
        }

        var path = _paths.GetCustomIconPath(customIconFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            return IsValidImagePayload(bytes) ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    public void DeleteCustomIcon(string? customIconFileName)
    {
        if (string.IsNullOrWhiteSpace(customIconFileName))
        {
            return;
        }

        try
        {
            var path = _paths.GetCustomIconPath(customIconFileName);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Abaikan error penghapusan file sisa
        }
    }

    public int GetCachedFaviconCount()
    {
        if (!Directory.Exists(_paths.IconsDirectory))
        {
            return 0;
        }

        try
        {
            return Directory.EnumerateFiles(_paths.IconsDirectory, "*.png", SearchOption.TopDirectoryOnly).Count();
        }
        catch
        {
            return 0;
        }
    }

    public int ClearFaviconCache()
    {
        _negativeCache.Clear();

        if (!Directory.Exists(_paths.IconsDirectory))
        {
            return 0;
        }

        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(_paths.IconsDirectory, "*.png", SearchOption.TopDirectoryOnly))
        {
            try
            {
                File.Delete(file);
                removed++;
            }
            catch
            {
                // Lewati file yang sedang terkunci
            }
        }

        return removed;
    }

    public static bool IsValidImagePayload(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12)
        {
            return false;
        }

        // PNG
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return true;
        }

        // JPEG
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return true;
        }

        // GIF
        if (bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8')
        {
            return true;
        }

        // BMP
        if (bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
        {
            return true;
        }

        // ICO / CUR
        if (bytes[0] == 0x00 && bytes[1] == 0x00 && (bytes[2] == 0x01 || bytes[2] == 0x02) && bytes[3] == 0x00)
        {
            return true;
        }

        // WEBP (RIFF....WEBP)
        if (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            return true;
        }

        return false;
    }

    private static bool TryConvertAndResizeToPng(byte[] rawBytes, int maxDimension, out byte[] pngBytes)
    {
        pngBytes = [];
        try
        {
            using var inputMs = new MemoryStream(rawBytes);
            Image? source = null;
            try
            {
                if (rawBytes.Length >= 4 && rawBytes[0] == 0x00 && rawBytes[1] == 0x00 && rawBytes[2] == 0x01 && rawBytes[3] == 0x00)
                {
                    using var ico = new Icon(inputMs);
                    source = ico.ToBitmap();
                }
                else
                {
                    source = Image.FromStream(inputMs);
                }

                if (source.Width <= 0 || source.Height <= 0)
                {
                    return false;
                }

                var scale = Math.Min(1.0, Math.Min((double)maxDimension / source.Width, (double)maxDimension / source.Height));
                var targetW = Math.Max(1, (int)Math.Round(source.Width * scale));
                var targetH = Math.Max(1, (int)Math.Round(source.Height * scale));

                using var dest = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(dest))
                {
                    g.Clear(Color.Transparent);
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(source, new Rectangle(0, 0, targetW, targetH));
                }

                using var outputMs = new MemoryStream();
                dest.Save(outputMs, ImageFormat.Png);
                pngBytes = outputMs.ToArray();
                return pngBytes.Length > 0;
            }
            finally
            {
                source?.Dispose();
            }
        }
        catch
        {
            return false;
        }
    }

    private static void WriteBytesAtomic(string path, byte[] data)
    {
        var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmpPath, data);
        File.Move(tmpPath, path, overwrite: true);
    }

    [GeneratedRegex("^[a-z0-9.-]+$")]
    private static partial Regex SafeDomainRegex();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{1,30}$")]
    private static partial Regex SingleBrandTokenRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex("[^a-zA-Z0-9_-]")]
    private static partial Regex SafeFileTokenRegex();
}
