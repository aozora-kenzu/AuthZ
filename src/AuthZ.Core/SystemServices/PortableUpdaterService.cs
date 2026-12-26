using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AuthZ.Core.Models;
using AuthZ.Core.Storage;

namespace AuthZ.Core.SystemServices;

// Pengecek dan pemasang pembaruan portabel otomatis/manual via GitHub Releases API
public sealed class PortableUpdaterService
{
    public const string RepoOwner = "aozora-kenzu";
    public const string RepoName = "AuthZ";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";

    private readonly HttpClient _http;
    private readonly PortablePaths _paths;

    public PortableUpdaterService(HttpClient http, PortablePaths paths)
    {
        _http = http;
        _paths = paths;
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        var cleanCurrent = NormalizeSemVer(currentVersion);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("AuthZ", cleanCurrent));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode == 404)
            {
                return new UpdateCheckResult(
                    cleanCurrent,
                    cleanCurrent,
                    false,
                    ReleasesPageUrl,
                    null,
                    null,
                    null,
                    string.Empty,
                    "No published GitHub releases yet.");
            }

            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? cleanCurrent : cleanCurrent;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;
            var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
            var latest = NormalizeSemVer(tag);

            string? exeUrl = null;
            string? shaUrl = null;
            string? assetName = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
                    var dl = asset.TryGetProperty("browser_download_url", out var dlEl) ? dlEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(dl))
                    {
                        continue;
                    }

                    if (name.Equals("AuthZ.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exeUrl = dl;
                        assetName = name;
                    }
                    else if (name.Equals("AuthZ.exe.sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        shaUrl = dl;
                    }
                }
            }

            var available = CompareSemVer(latest, cleanCurrent) > 0;
            var status = available
                ? $"Update v{latest} is available."
                : $"You are up to date (v{cleanCurrent}).";

            return new UpdateCheckResult(
                cleanCurrent,
                latest,
                available,
                htmlUrl,
                exeUrl,
                shaUrl,
                assetName,
                notes,
                status);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                cleanCurrent,
                cleanCurrent,
                false,
                ReleasesPageUrl,
                null,
                null,
                null,
                string.Empty,
                $"Update check failed: {ex.Message}");
        }
    }

    public async Task<string> DownloadAndVerifyUpdateAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl))
        {
            throw new InvalidOperationException("No portable .exe asset found in the latest GitHub release.");
        }

        _paths.EnsureDirectories();
        var stagedExe = Path.Combine(_paths.UpdatesDirectory, $"AuthZ-{update.LatestVersion}.exe.new");

        using var req = new HttpRequestMessage(HttpMethod.Get, update.DownloadUrl);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("AuthZ", update.CurrentVersion));

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
        await using (var remote = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var local = File.Create(stagedExe))
        {
            var buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await remote.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await local.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                readTotal += read;
                if (totalBytes > 0)
                {
                    progress?.Report(Math.Clamp((double)readTotal / totalBytes, 0.0, 1.0));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(update.Sha256Url))
        {
            using var shaReq = new HttpRequestMessage(HttpMethod.Get, update.Sha256Url);
            shaReq.Headers.UserAgent.Add(new ProductInfoHeaderValue("AuthZ", update.CurrentVersion));
            using var shaResp = await _http.SendAsync(shaReq, ct).ConfigureAwait(false);
            shaResp.EnsureSuccessStatusCode();

            var shaContent = (await shaResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
            var expectedHash = shaContent.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(expectedHash) || expectedHash.Length != 64)
            {
                throw new InvalidDataException("Invalid SHA-256 checksum file format.");
            }

            await using var checkStream = File.OpenRead(stagedExe);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(checkStream, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(stagedExe); } catch { }
                throw new CryptographicException($"SHA-256 checksum mismatch! Expected {expectedHash}, got {actualHash}.");
            }
        }

        progress?.Report(1.0);
        return stagedExe;
    }

    // Meluncurkan skrip PowerShell tersembunyi untuk mengganti AuthZ.exe secara aman tanpa menyentuh folder data/
    public void LaunchSwapHelperAndPrepareRestart(string stagedExePath, string targetExePath)
    {
        if (!File.Exists(stagedExePath))
        {
            throw new FileNotFoundException("Staged update executable not found.", stagedExePath);
        }

        _paths.EnsureDirectories();
        var scriptPath = Path.Combine(_paths.UpdatesDirectory, "apply-update.ps1");
        var pid = Environment.ProcessId;

        var script = $$"""
            param(
                [int]$WaitPid,
                [string]$StagedExe,
                [string]$TargetExe
            )
            $ErrorActionPreference = 'Stop'
            $deadline = (Get-Date).AddSeconds(30)
            while ((Get-Date) -lt $deadline) {
                if (-not (Get-Process -Id $WaitPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 250
            }
            Start-Sleep -Milliseconds 350
            $backup = "$TargetExe.bak"
            try {
                if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
                if (Test-Path -LiteralPath $TargetExe) { Move-Item -LiteralPath $TargetExe -Destination $backup -Force }
                Move-Item -LiteralPath $StagedExe -Destination $TargetExe -Force
                Start-Process -FilePath $TargetExe -WorkingDirectory (Split-Path -Parent $TargetExe)
                Start-Sleep -Seconds 2
                if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
            } catch {
                if ((Test-Path -LiteralPath $backup) -and (-not (Test-Path -LiteralPath $TargetExe))) {
                    Move-Item -LiteralPath $backup -Destination $TargetExe -Force -ErrorAction SilentlyContinue
                }
                if (Test-Path -LiteralPath $TargetExe) {
                    Start-Process -FilePath $TargetExe -WorkingDirectory (Split-Path -Parent $TargetExe)
                }
            } finally {
                Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
            }
            """;

        var crlfScript = script.Replace("\r\n", "\n").Replace("\n", "\r\n");
        File.WriteAllText(scriptPath, crlfScript, Encoding.ASCII);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -WaitPid {pid} -StagedExe \"{stagedExePath}\" -TargetExe \"{targetExePath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        Process.Start(psi);
    }

    public static string NormalizeSemVer(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return "0.0.0";
        }

        var trimmed = version.Trim().TrimStart('v', 'V');
        var plusIdx = trimmed.IndexOf('+');
        if (plusIdx > 0)
        {
            trimmed = trimmed[..plusIdx];
        }

        return trimmed;
    }

    public static int CompareSemVer(string? left, string? right)
    {
        var lParts = SplitSemVer(NormalizeSemVer(left));
        var rParts = SplitSemVer(NormalizeSemVer(right));

        if (lParts.Major != rParts.Major) return lParts.Major.CompareTo(rParts.Major);
        if (lParts.Minor != rParts.Minor) return lParts.Minor.CompareTo(rParts.Minor);
        if (lParts.Patch != rParts.Patch) return lParts.Patch.CompareTo(rParts.Patch);

        var lPre = string.IsNullOrEmpty(lParts.PreRelease);
        var rPre = string.IsNullOrEmpty(rParts.PreRelease);
        if (lPre && !rPre) return 1;
        if (!lPre && rPre) return -1;
        return string.Compare(lParts.PreRelease, rParts.PreRelease, StringComparison.OrdinalIgnoreCase);
    }

    private static (int Major, int Minor, int Patch, string PreRelease) SplitSemVer(string v)
    {
        var dash = v.IndexOf('-');
        var core = dash > 0 ? v[..dash] : v;
        var pre = dash > 0 ? v[(dash + 1)..] : string.Empty;
        var nums = core.Split('.');
        var major = nums.Length > 0 && int.TryParse(nums[0], out var m) ? m : 0;
        var minor = nums.Length > 1 && int.TryParse(nums[1], out var n) ? n : 0;
        var patch = nums.Length > 2 && int.TryParse(nums[2], out var p) ? p : 0;
        return (major, minor, patch, pre);
    }
}
