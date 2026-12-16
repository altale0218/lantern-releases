using L = Lantern.Core.UiText;
using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Lantern.AppLogic;

public sealed record ServerRelease(string Version,string Platform,string Channel,string Source,long Size,string Sha256,string Notes,int? VersionCode=null)
{
    internal const long MaxBytes=256L*1024*1024;
    internal string FileName => Platform switch
    {
        "Android" => "Lantern-Android.apk",
        "iOS" or "iPadOS" => "Lantern-iOS.ipa",
        _ => "Lantern-Windows.zip"
    };

    internal bool IsValid()
    {
        bool origin = Platform switch
        {
            "iOS" or "iPadOS" => Source is "altstore" or "altstore-cn" && Channel=="beta" && VersionCode is null,
            "Android" or "Windows" => Source is "github" or "gitee" && Channel is "stable" or "beta" &&
                (Platform=="Android" ? VersionCode is >0 : VersionCode is null),
            _ => false
        };
        return origin && ServerUpdateClient.TryVersion(Version,out _) && Size is >0 and <=MaxBytes &&
            Sha256 is {Length:64} && Sha256.All(Uri.IsHexDigit) && Notes is {Length:<=6000};
    }

    internal async Task VerifyFileAsync(string path,CancellationToken token)
    {
        if(!IsValid())throw new InvalidDataException(L.T("服务器更新清单无效"));
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        if(stream.Length!=Size||!CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(stream,token),Convert.FromHexString(Sha256)))
            throw new CryptographicException(L.T("安装包大小或 SHA-256 校验失败"));
    }
}

internal sealed record ServerProbe(string Id,string Status,ServerRelease? Release=null);
internal sealed record ServerCheck(ServerRelease? Release,ServerProbe[] Sources);

public sealed class ServerUpdateClient : IDisposable
{
    private const int CatalogPageSize=30,CatalogPageLimit=4;
    private const string ChecksumAsset="SHA256SUMS.txt";
    private record Mirror(string Id,Uri Catalog,Uri StaticCatalog,string Releases,string[] Hosts)
    {
        public Uri CatalogPage(int page) => new(Catalog,$"?per_page={CatalogPageSize}&page={page}"+(Id=="gitee"?"&direction=desc":""));
    }
    private record RemoteAsset(string Name,[property:JsonPropertyName("browser_download_url")] string? BrowserUrl,long? Size,string? Digest);
    private record RemoteRelease([property:JsonPropertyName("tag_name")] string TagName,bool Draft,bool Prerelease,string? Body,RemoteAsset[]? Assets);
    private readonly record struct CatalogResult((Version Version,RemoteRelease Release)? Candidate,bool Complete);

    private static readonly Mirror[] Mirrors =
    [
        new("github",new("https://api.github.com/repos/altale0218/lantern-releases/releases"),
            new("https://raw.githubusercontent.com/altale0218/lantern-releases/lantern-update-catalog/github/"),
            "https://github.com/altale0218/lantern-releases/releases/download/",["api.github.com","github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"]),
        new("gitee",new("https://gitee.com/api/v5/repos/altalatic/lantern-releases/releases"),
            new("https://raw.giteeusercontent.com/altalatic/lantern-releases/raw/lantern-update-catalog/gitee/"),
            "https://gitee.com/altalatic/lantern-releases/releases/download/",["gitee.com","foruda.gitee.com"])
    ];
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){MaxDepth=20};
    private readonly HttpClient http;
    // Keep one slow native HTTP handler from blocking the other provider or
    // accumulating unlimited outstanding requests when cancellation is ignored.
    private readonly SemaphoreSlim githubChecks=new(2,2),giteeChecks=new(2,2);

    public ServerUpdateClient(HttpMessageHandler? transport=null)
    {
        http=new(transport??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=Timeout.InfiniteTimeSpan};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Lantern-Update/1.0");
    }

    internal static bool TryVersion(string? text,out Version version)
    {
        version=new();
        if(text is null||text.Length>29||!Regex.IsMatch(text,@"\A(?:0|[1-9][0-9]{0,8})(?:\.(?:0|[1-9][0-9]{0,8})){2}\z")||!Version.TryParse(text,out var parsed))return false;
        version=parsed;
        return true;
    }

    internal async Task<ServerCheck> CheckAsync(string platform,string channel,string selected,Version installed,int? installedCode,CancellationToken token)
    {
        if(platform is not ("Android" or "Windows") || channel is not ("stable" or "beta") || selected is not ("auto" or "github" or "gitee"))
            throw new InvalidDataException(L.T("更新平台、渠道或来源无效"));
        var probes=await Task.WhenAll(Mirrors.Where(m=>selected=="auto"||m.Id==selected).Select(BoundedCheck));
        async Task<ServerProbe> BoundedCheck(Mirror mirror)
        {
            var slots=mirror.Id=="github"?githubChecks:giteeChecks;
            if(!slots.Wait(0))return new(mirror.Id,"timeout");
            var probe=Task.Run(async()=>
            {
                try{return await ProbeAsync(mirror,platform,channel,installed,installedCode,token).ConfigureAwait(false);}
                catch(Exception error)when(error is not (OutOfMemoryException or OperationCanceledException))
                {return new ServerProbe(mirror.Id,"unavailable");}
                finally{slots.Release();}
            });
            try{return await probe.WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);}
            catch(TimeoutException){return new(mirror.Id,"timeout");}
        }
        var available=probes.Where(p=>p.Release is not null).Select(p=>p.Release!).OrderByDescending(r=>Version.Parse(r.Version)).ToArray();
        var newest=available.FirstOrDefault();
        if(newest is not null&&available.Any(r=>r.Version==newest.Version&&(r.Sha256!=newest.Sha256||r.Size!=newest.Size||r.VersionCode!=newest.VersionCode)))
            return new(null,probes.Select(p=>p.Release?.Version==newest.Version?p with{Status="conflict",Release=null}:p).ToArray());
        return new(newest,probes);
    }

    public const string AltStoreSource = "https://raw.githubusercontent.com/altale0218/lantern-releases/lantern-update-catalog/altstore-beta.json";
    public const string AltStoreChinaSource = "https://raw.giteeusercontent.com/altalatic/lantern-releases/raw/lantern-update-catalog/altstore-cn-beta.json";
    public static string AppleFeed(string source) => source switch
    {
        "github" => AltStoreSource, "gitee" => AltStoreChinaSource,
        _ => throw new InvalidDataException(L.T("请先确认更新线路"))
    };
    public static string ApplePackage(string version, string source = "github") =>
        Mirrors.Single(m => m.Id == source).Releases + "v" + version + "/Lantern-iOS.ipa";
    private record AppleVersion(string Version, string DownloadURL, long Size, string LocalizedDescription, string Sha256);
    private record AppleApp(string BundleIdentifier, AppleVersion[] Versions);
    private record AppleSource(AppleApp[] Apps);

    internal record AppleProbe(string Id, long Milliseconds, OtaView Result,
        int Attempts = 0, int Failures = 0, long BytesPerSecond = 0, int? Variation = null)
    {
        public bool Usable => Result.Release != null && Attempts > Failures;
        // Prefer completed samples, then estimated transfer cost with a variation penalty.
        public double Cost => !Usable ? double.PositiveInfinity :
            Milliseconds / 1000d + Result.Release!.Size / (double)BytesPerSecond * (1 + (Variation ?? 100) / 100d);
    }

    internal async Task<AppleProbe[]> MeasureAppleFeedsAsync(string platform, CancellationToken token)
    {
        async Task<AppleProbe> Probe(string id)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var result = await CheckAltStoreAsync(platform, token, id, 6);
            long latency = Math.Max(1, (long)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if (result.Release is not {} release) return new(id, latency, result);
            const int attempts = 3;
            var rates = new List<double>(attempts);
            // Never store probe data or reuse it for installation. Some CDNs ignore Range.
            int length = (int)Math.Min(256 * 1024, release.Size / 4);
            if (length == 0) return new(id, latency, result);
            var mirror = Mirrors.Single(m => m.Id == id);
            var url = new Uri(ApplePackage(release.Version, id));
            byte[] buffer = new byte[Math.Min(length, 32768)];
            for (int i = 0; i < attempts; i++)
            {
                token.ThrowIfCancellationRequested();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(4));
                try
                {
                    long offset = i * length;
                    start = System.Diagnostics.Stopwatch.GetTimestamp();
                    using var response = await RequestAsync(mirror, url, HttpMethod.Get, deadline.Token,
                        sample: new RangeHeaderValue(offset, offset + length - 1));
                    var headers = response.Content.Headers;
                    if (response.StatusCode == HttpStatusCode.PartialContent)
                    {
                        var range = headers.ContentRange;
                        if (range?.Unit != "bytes" || range.From != offset || range.To != offset + length - 1 ||
                            range.Length != release.Size || headers.ContentLength is long size && size != length) continue;
                    }
                    else if (response.StatusCode != HttpStatusCode.OK || headers.ContentLength != release.Size) continue;
                    await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
                    for (int left = length; left > 0;)
                    {
                        int read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(left, buffer.Length)), deadline.Token);
                        if (read == 0) throw new EndOfStreamException();
                        left -= read;
                    }
                    double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
                    rates.Add(length / Math.Max(.001, seconds));
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException) { }
            }
            token.ThrowIfCancellationRequested();
            var average = rates.Count == 0 ? 0 : rates.Average();
            int? variation = rates.Count < 2 ? null :
                (int)Math.Round(100 * Math.Sqrt(rates.Average(r => Math.Pow(r - average, 2))) / average);
            return new(id, latency, result, attempts, attempts - rates.Count,
                rates.Count == 0 ? 0 : Math.Max(1, (long)rates.Order().ElementAt((rates.Count - 1) / 2)), variation);
        }
        return await Task.WhenAll(Probe("github"), Probe("gitee"));
    }

    internal async Task<OtaView> CheckAltStoreAsync(string platform, CancellationToken token, string source = "github", int seconds = 12)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            var url = new Uri(AppleFeed(source));
            var mirror = Mirrors.Single(m => m.Id == source);
            var data = await ReadAsync(mirror with { Hosts = [url.IdnHost] }, url, 128 * 1024, deadline.Token, noRedirect: true);
            var app = JsonSerializer.Deserialize<AppleSource>(data, Json)?.Apps?
                .FirstOrDefault(item => item?.BundleIdentifier == AppRelease.PackageId);
            var entry = app?.Versions?.FirstOrDefault();
            if (entry is null || !TryVersion(entry.Version, out var version) ||
                entry.DownloadURL != ApplePackage(entry.Version, source) || entry.Size is <= 0 or > ServerRelease.MaxBytes ||
                entry.Sha256 is not { Length: 64 } || !entry.Sha256.All(Uri.IsHexDigit) ||
                entry.LocalizedDescription is not { Length: <= 6000 })
                return new("failed", L.T("AltStore 更新源信息无效，请稍后重试"));
            var installed = Version.Parse(AppRelease.Version);
            var release = new ServerRelease(entry.Version, platform, "beta", source == "gitee" ? "altstore-cn" : "altstore", entry.Size, entry.Sha256, entry.LocalizedDescription);
            if (version < installed) return new("current", L.T("当前版本高于更新源版本"),Outcome:"ahead");
            return version == installed ? new("current", L.T("已是最新测试版"), release)
                : new("available", L.T("在 AltStore Classic 中确认更新"), release);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new("failed", L.T("连接 AltStore 更新源超时，请重试")); }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or InvalidDataException)
        { return new("failed", L.T("暂时无法读取 AltStore 更新源，请检查网络后重试")); }
    }

    private async Task<ServerProbe> ProbeAsync(Mirror mirror,string platform,string channel,Version installed,int? installedCode,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var ct=deadline.Token;
        try
        {
            string name=platform=="Android"?"Lantern-Android.apk":"Lantern-Windows.zip";
            var (candidate,complete)=await ReadCatalogAsync(mirror,channel,name,installed,ct);
            if(candidate is not { } match || match.Version<=installed)
                return new(mirror.Id,!complete?"limited":candidate is null?"empty":"current");
            var (latest,release)=match;

            string notes=release.Body??"";
            int? versionCode=platform=="Android"?ParseAndroidVersionCode(notes):null;
            if(platform=="Android"&&(installedCode is not >0||versionCode<=installedCode))
                throw new InvalidDataException(L.T("服务器 Android 版本号不递增"));

            var package=FindAsset(mirror,release,name);
            var checksum=FindAsset(mirror,release,ChecksumAsset);
            var sum=ReadAsync(mirror,checksum,16*1024,ct);
            var asset=release.Assets!.Single(a=>a?.Name==name);
            var length=PackageLengthAsync(mirror,package,asset.Size,ct);
            await Task.WhenAll(sum,length);
            string digest=ParseChecksum(await sum,name);
            string? reported=asset.Digest;
            if(reported is not null&&!reported.Equals("sha256:"+digest,StringComparison.OrdinalIgnoreCase))throw new CryptographicException(L.T("发行附件摘要不一致"));
            var selected=new ServerRelease(latest.ToString(),platform,channel,mirror.Id,await length,digest,notes[..Math.Min(6000,notes.Length)],versionCode);
            if(!selected.IsValid())throw new InvalidDataException(L.T("版本或安装包信息无效"));
            return new(mirror.Id,"available",selected);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){return new(mirror.Id,"timeout");}
        catch(HttpRequestException){return new(mirror.Id,"unavailable");}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or CryptographicException){return new(mirror.Id,"invalid");}
    }

    private async Task<CatalogResult> ReadCatalogAsync(Mirror mirror,string channel,string packageName,Version installed,CancellationToken token)
    {
        CatalogResult primary;
        try { primary=await FindCandidateAsync(mirror,channel,packageName,installed,token); }
        catch(HttpRequestException ex) when(ex.StatusCode is null or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or
            HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {
            if(await ReadStaticCatalogAsync(mirror,channel,packageName,token) is { } fallback)return fallback;
            throw;
        }
        if(primary.Candidate is { } match&&match.Version>installed)return primary;
        try
        {
            if(await ReadStaticCatalogAsync(mirror,channel,packageName,token) is not { } fallback)return primary;
            var candidate=primary.Candidate;
            if(fallback.Candidate is { } newer&&(candidate is null||newer.Version>candidate.Value.Version))
                candidate=newer;
            return new(candidate,primary.Complete||fallback.Complete);
        }
        catch(Exception ex) when(ex is HttpRequestException or IOException or InvalidDataException or JsonException)
        {
            return primary;
        }
    }

    private async Task<CatalogResult?> ReadStaticCatalogAsync(Mirror mirror,string channel,string packageName,CancellationToken token)
    {
        var url=new Uri(mirror.StaticCatalog,channel+".json");
        byte[] data;
        try { data=await ReadAsync(mirror with{Hosts=[url.IdnHost]},url,64*1024,token,noRedirect:true); }
        catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.NotFound){return null;}
        var releases=JsonSerializer.Deserialize<RemoteRelease[]>(data,Json);
        if(releases is null or {Length:>1})throw new InvalidDataException(L.T("备用更新清单无效"));
        var candidate=RankReleases(releases,channel=="beta",packageName);
        if(releases.Length==1&&candidate is null)throw new InvalidDataException(L.T("备用更新清单的频道或版本无效"));
        return new(candidate,true);
    }

    private async Task<CatalogResult> FindCandidateAsync(
        Mirror mirror,string channel,string packageName,Version installed,CancellationToken token)
    {
        (Version Version,RemoteRelease Release)? best=null;
        bool prerelease=channel=="beta";
        for(int page=1;page<=CatalogPageLimit;page++)
        {
            var data=await ReadAsync(mirror,mirror.CatalogPage(page),2*1024*1024,token);
            var releases=JsonSerializer.Deserialize<RemoteRelease[]>(data,Json)??throw new InvalidDataException(L.T("服务器发行列表无效"));
            if(RankReleases(releases,prerelease,packageName) is { } ranked&&(best is null||ranked.Version>best.Value.Version))best=ranked;
            if(releases.Length<CatalogPageSize)return new(best,true);
            if(best is { } match&&match.Version>installed)return new(best,false);
        }
        return new(best,false);
    }

    private static (Version Version,RemoteRelease Release)? RankReleases(RemoteRelease[] releases,bool prerelease,string packageName)
    {
        (Version Version,RemoteRelease Release)? best=null;
        foreach(var item in releases)
        {
            if(item is null||item.Draft||item.Prerelease!=prerelease||item.TagName is not {Length:>1} tag||tag[0]!='v'||!TryVersion(tag[1..],out var version))continue;
            if(item.Assets is not { } assets||!assets.Any(asset=>asset?.Name==packageName)||!assets.Any(asset=>asset?.Name==ChecksumAsset))continue;
            if(best is null||version>best.Value.Version)best=(version,item);
        }
        return best;
    }

    private static int ParseAndroidVersionCode(string notes)
    {
        var matches=Regex.Matches(notes,@"\bversionCode[ \t]+([1-9][0-9]{0,8})\b");
        if(matches.Count!=1||!int.TryParse(matches[0].Groups[1].Value,out int code))
            throw new InvalidDataException(L.T("发行说明缺少唯一的 Android versionCode"));
        return code;
    }

    private static Uri FindAsset(Mirror mirror,RemoteRelease release,string name)
    {
        var assets=release.Assets?.Where(a=>a?.Name==name).ToArray();
        string exact=mirror.Releases+release.TagName+"/"+name;
        if(assets is not {Length:1}||assets[0].BrowserUrl!=exact)throw new InvalidDataException(L.T("发行附件缺失或链接无效"));
        return new Uri(exact);
    }

    private static string ParseChecksum(byte[] bytes,string name)
    {
        string pattern=@"^([0-9a-fA-F]{64})[ \t]+\*?"+Regex.Escape(name)+@"\r?$";
        var rows=Regex.Matches(System.Text.Encoding.UTF8.GetString(bytes),pattern,RegexOptions.Multiline);
        if(rows.Count!=1)throw new InvalidDataException(L.T("安装包校验清单缺失或歧义"));
        return rows[0].Groups[1].Value.ToLowerInvariant();
    }

    private async Task<long> PackageLengthAsync(Mirror mirror,Uri url,long? reported,CancellationToken token)
    {
        if(reported is >0 and <=ServerRelease.MaxBytes)return reported.Value;
        using var response=await RequestAsync(mirror,url,HttpMethod.Head,token);
        return response.Content.Headers.ContentLength??throw new InvalidDataException(L.T("服务器未返回安装包大小"));
    }

    private async Task<byte[]> ReadAsync(Mirror mirror,Uri url,int max,CancellationToken token,bool noRedirect=false)
    {
        using var response=await RequestAsync(mirror,url,HttpMethod.Get,token,noRedirect);
        long? length=response.Content.Headers.ContentLength;
        if(length>max)throw new InvalidDataException(L.T("更新服务器响应过大"));
        await using var stream=await response.Content.ReadAsStreamAsync(token);
        const int chunkSize=8192;
        using var content=new MemoryStream((int)(length??Math.Min(max,chunkSize)));
        var chunk=ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            while(true)
            {
                int remaining=max-(int)content.Length;
                int count=await stream.ReadAsync(chunk.AsMemory(0,Math.Min(chunkSize,remaining+1)),token);
                if(count==0)return content.ToArray();
                if(count>remaining)throw new InvalidDataException(L.T("更新服务器响应过大"));
                content.Write(chunk,0,count);
            }
        }
        finally{ArrayPool<byte>.Shared.Return(chunk);}
    }

    internal async Task DownloadAsync(ServerRelease release,string path,Action<long> progress,CancellationToken token)
    {
        if(!release.IsValid())throw new InvalidDataException(L.T("更新包清单无效"));
        var origin = release.Source switch { "altstore" => "github", "altstore-cn" => "gitee", _ => release.Source };
        var mirror=Mirrors.Single(m=>m.Id==origin);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(15));
        var ct=deadline.Token;
        var url=new Uri(mirror.Releases+"v"+release.Version+"/"+release.FileName);
        using var response=await RequestAsync(mirror,url,HttpMethod.Get,ct);
        if(response.Content.Headers.ContentLength is long size&&size!=release.Size)throw new InvalidDataException(L.T("服务器文件大小已变化，请重新检查更新"));
        await using var data=await response.Content.ReadAsStreamAsync(ct);
        await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=ArrayPool<byte>.Shared.Rent(65536);
        long total=0;
        try
        {
            int count;
            while((count=await data.ReadAsync(buffer.AsMemory(0,65536),ct))!=0)
            {
                total+=count;
                if(total>release.Size)throw new InvalidDataException(L.T("服务器文件超出预期大小"));
                hash.AppendData(buffer,0,count);
                await file.WriteAsync(buffer.AsMemory(0,count),ct);
                progress(total);
            }
        }
        finally{ArrayPool<byte>.Shared.Return(buffer);}
        if(total!=release.Size||!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(),Convert.FromHexString(release.Sha256)))
            throw new CryptographicException(L.T("下载文件的 SHA-256 校验失败"));
    }

    private async Task<HttpResponseMessage> RequestAsync(Mirror mirror,Uri url,HttpMethod method,CancellationToken token,bool noRedirect=false,RangeHeaderValue? sample=null)
    {
        for(int hop=0;hop<=5;hop++)
        {
            if(url.Scheme!=Uri.UriSchemeHttps||!url.IsDefaultPort||url.UserInfo.Length!=0||!mirror.Hosts.Contains(url.IdnHost,StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("更新服务器跳转地址无效"));
            var response=await SendWithRetryAsync(mirror,url,method,token,sample);
            if(response.IsSuccessStatusCode)return response;
            var status=response.StatusCode;
            var location=response.Headers.Location;
            response.Dispose();
            if((int)status is not (301 or 302 or 303 or 307 or 308))throw new HttpRequestException(L.T("更新服务器不可用"),null,status);
            if(noRedirect)throw new InvalidDataException(L.T("备用更新清单地址不能重定向"));
            if(location is null||hop==5)throw new InvalidDataException(L.T("更新服务器重定向过多或缺少地址"));
            url=new Uri(url,location);
        }
        throw new InvalidDataException(L.T("更新服务器重定向过多"));
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(Mirror mirror,Uri url,HttpMethod method,CancellationToken token,RangeHeaderValue? sample=null)
    {
        if (sample != null)
        {
            // Count a failed sample as-is. Retrying would conceal intermittent errors.
            using var probe = new HttpRequestMessage(method, url);
            probe.Headers.Range = sample;
            probe.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            return await http.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, token);
        }
        for(int attempt=0;;attempt++)
        {
            try
            {
                using var request=new HttpRequestMessage(method,url);
                if(url.Host==mirror.Catalog.Host&&url.AbsolutePath==mirror.Catalog.AbsolutePath)
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
                bool retry=attempt==0&&response.Headers.RetryAfter is null&&response.StatusCode is
                    HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
                if(!retry)return response;
                response.Dispose();
            }
            catch(HttpRequestException ex) when(attempt==0&&(ex.HttpRequestError is
                HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded or HttpRequestError.SecureConnectionError))
            {
                // The retry opens a fresh request with the same HTTPS and host checks.
            }
            await Task.Delay(TimeSpan.FromMilliseconds(200),token);
        }
    }

    public void Dispose()=>http.Dispose();
}
