using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http.Headers;
using AuthZ.Core.Icons;
using AuthZ.Core.Models;
using AuthZ.Core.Storage;
using Xunit;

namespace AuthZ.Core.Tests;

public sealed class FaviconServiceTests : IDisposable
{
    private readonly string _tempDir;

    public FaviconServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AuthZ_FaviconTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Theory]
    [InlineData("github.com", "github.com")]
    [InlineData("HTTPS://WWW.GitHub.com/login?next=1", "github.com")]
    [InlineData("gitlab.company.co.id:8443/users/sign_in", "gitlab.company.co.id")]
    [InlineData("admin@sub.example.org", "sub.example.org")]
    [InlineData("www.cloudflare.com", "cloudflare.com")]
    [InlineData("localhost", null)]
    [InlineData("not a domain", null)]
    [InlineData("../evil.com", null)]
    [InlineData("", null)]
    public void NormalizeDomain_HandlesUrlsAndRejectsInvalidInputs(string input, string? expected)
    {
        Assert.Equal(expected, FaviconService.NormalizeDomain(input));
    }

    [Theory]
    [InlineData("gitlab.internal.id", "GitHub", "gitlab.internal.id")]
    [InlineData("", "github.com", "github.com")]
    [InlineData("", "GitHub", "github.com")]
    [InlineData("", "AWS Root", "aws.amazon.com")]
    [InlineData("", "Proton Mail", "proton.me")]
    [InlineData("", "Cloudflare", "cloudflare.com")]
    [InlineData("", "Stripe", "stripe.com")]
    [InlineData("", "MyCustomSaaS", "mycustomsaas.com")]
    [InlineData("", "Hardware Token", null)]
    public void ResolveDomain_FollowsPriorityOrder(string websiteDomain, string issuer, string? expected)
    {
        var acc = new OtpAccount
        {
            WebsiteDomain = websiteDomain,
            Issuer = issuer
        };

        Assert.Equal(expected, FaviconService.ResolveDomain(acc));
    }

    [Fact]
    public async Task GetOrFetchFaviconAsync_CachesValidPngAndServesOfflineAfterward()
    {
        var pngBytes = CreateSamplePngBytes(64, 64);
        var callCount = 0;

        using var handler = new StubHttpMessageHandler(req =>
        {
            callCount++;
            Assert.Contains("google.com/s2/favicons", req.RequestUri!.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("domain=github.com", req.RequestUri!.ToString(), StringComparison.OrdinalIgnoreCase);
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(pngBytes)
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return resp;
        });

        using var http = new HttpClient(handler);
        var paths = new PortablePaths(_tempDir);
        var service = new FaviconService(http, paths);

        // First call fetches from Google endpoint and writes data/icons/github.com.png
        var first = await service.GetOrFetchFaviconAsync("github.com", allowNetwork: true);
        Assert.NotNull(first);
        Assert.Equal(pngBytes, first);
        Assert.Equal(1, callCount);
        Assert.True(File.Exists(paths.GetCachedFaviconPath("github.com")));
        Assert.Equal(1, service.GetCachedFaviconCount());

        // Second call hits disk cache with zero network requests
        var second = await service.GetOrFetchFaviconAsync("github.com", allowNetwork: false);
        Assert.NotNull(second);
        Assert.Equal(pngBytes, second);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task GetOrFetchFaviconAsync_RejectsHttp404FallbackGlobeAndDoesNotCache()
    {
        var globePng = CreateSamplePngBytes(16, 16);
        var callCount = 0;

        using var handler = new StubHttpMessageHandler(_ =>
        {
            callCount++;
            var resp = new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new ByteArrayContent(globePng)
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return resp;
        });

        using var http = new HttpClient(handler);
        var paths = new PortablePaths(_tempDir);
        var service = new FaviconService(http, paths);

        var result = await service.GetOrFetchFaviconAsync("nonexistent-service.invalid", allowNetwork: true);
        Assert.Null(result);
        Assert.Equal(1, callCount);
        Assert.Equal(0, service.GetCachedFaviconCount());
        Assert.False(File.Exists(paths.GetCachedFaviconPath("nonexistent-service.invalid")));

        // Negative cache prevents repeated requests during the same session
        var retry = await service.GetOrFetchFaviconAsync("nonexistent-service.invalid", allowNetwork: true);
        Assert.Null(retry);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task GetOrFetchFaviconAsync_RespectsAllowNetworkFalse()
    {
        var callCount = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var http = new HttpClient(handler);
        var paths = new PortablePaths(_tempDir);
        var service = new FaviconService(http, paths);

        var result = await service.GetOrFetchFaviconAsync("stripe.com", allowNetwork: false);
        Assert.Null(result);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task CustomIconRoundTrip_AndClearCachePreservesCustomIcons()
    {
        var sourcePngPath = Path.Combine(_tempDir, "source-logo.png");
        File.WriteAllBytes(sourcePngPath, CreateSamplePngBytes(256, 256));

        var faviconPng = CreateSamplePngBytes(64, 64);
        using var handler = new StubHttpMessageHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(faviconPng)
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return resp;
        });

        using var http = new HttpClient(handler);
        var paths = new PortablePaths(_tempDir);
        var service = new FaviconService(http, paths);

        // Cache one favicon + save one custom icon
        _ = await service.GetOrFetchFaviconAsync("cloudflare.com", allowNetwork: true);
        var customFileName = service.SaveCustomIconFromFile("acc_12345", sourcePngPath);

        Assert.Equal("acc_12345.png", customFileName);
        var loadedCustom = service.TryLoadCustomIconBytes(customFileName);
        Assert.NotNull(loadedCustom);

        // Verify resized to <= 128x128
        using (var ms = new MemoryStream(loadedCustom!))
        using (var img = Image.FromStream(ms))
        {
            Assert.True(img.Width <= 128 && img.Height <= 128);
        }

        // Clearing favicon cache removes cloudflare.com.png but preserves custom icon
        var removed = service.ClearFaviconCache();
        Assert.Equal(1, removed);
        Assert.Equal(0, service.GetCachedFaviconCount());
        Assert.NotNull(service.TryLoadCustomIconBytes(customFileName));

        // Deleting custom icon removes the file cleanly
        service.DeleteCustomIcon(customFileName);
        Assert.Null(service.TryLoadCustomIconBytes(customFileName));
    }

    private static byte[] CreateSamplePngBytes(int width, int height)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(255, 88, 166, 255));
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responder(request));
        }
    }
}
