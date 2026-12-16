using L = Lantern.Core.UiText;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Lantern.AppLogic;

public static class AppRelease
{
    public const string Version="0.7.50";
    public const int AndroidCode=83;
    public const string PackageId="com.lantern.transfer";
    public static string LocalNotes=>L.Notes(Notes,Version);
    public const string Notes="0.7.50\n• 调整传输进度字号。展开详情与切换收发筛选时，列表平滑过渡。\n• Windows 使用原生桌面界面，重做侧栏、滚动条与选项菜单。\n• 三端支持就地操作消息。短聊天从顶部开始显示，优化移动端设备列表和刷新图标。";
}

public record OtaView(string Phase="idle",string Message="",ServerRelease? Release=null,long Completed=0,double Speed=0,object? Sources=null,string Outcome="");

public sealed partial class AppController
{
    private bool releaseUnseen;
    private async Task AcknowledgeReleaseAsync()
    {await host.Secrets.SetAsync("lantern.release.seen",AppRelease.Version);releaseUnseen=false;}

    private readonly ServerUpdateClient serverUpdates=updateClient??new();
    private volatile OtaView ota=new();
    private readonly SemaphoreSlim otaGate=new(1);
    private CancellationTokenSource? otaCancel;
    private CancellationTokenSource? startupUpdateCancel;
    private Task startupUpdateJob=Task.CompletedTask;
    private bool SupportsServerUpdates=>host.Platform is "Android" or "Windows";
    private bool IsApple=>host.Platform is "iOS" or "iPadOS";
    private bool AppleRouteSelected => IsApple && settings.UpdateSource is "github" or "gitee";
    private ServerUpdateClient.AppleProbe[] appleChoices = [];

    private async Task<OtaView> MeasureAppleRoutesAsync(CancellationToken token)
    {
        appleChoices = [];
        var probes = await serverUpdates.MeasureAppleFeedsAsync(host.Platform, token);
        var valid = probes.Where(p => p.Usable)
            .OrderByDescending(p => Version.Parse(p.Result.Release!.Version)).ThenBy(p => p.Failures).ThenBy(p => p.Cost).ToArray();
        var newest = valid.FirstOrDefault()?.Result.Release;
        if (newest != null && probes.Any(p => p.Result.Release is {} r && r.Version == newest.Version &&
            (r.Size != newest.Size || !string.Equals(r.Sha256, newest.Sha256, StringComparison.OrdinalIgnoreCase))))
            return new("failed", L.T("两条线路的同版安装包校验信息不一致，已暂停选择。"));
        appleChoices = valid;
        var rows = probes.Select(p => new { p.Id, p.Milliseconds, p.Attempts, p.Failures, p.BytesPerSecond, p.Variation,
            version = p.Usable ? p.Result.Release?.Version : null, recommended = p.Id == valid.FirstOrDefault()?.Id }).ToArray();
        return valid.Length == 0 ? new("failed", L.T("两条线路均未完成有效采样，请检查网络后重测。"), Sources:rows)
            : new("choosing", L.T("优先选择版本较新、下载成功率高且速度稳定的线路。"), Sources:rows);
    }

    private async Task<object> ChooseAppleRouteAsync(string source)
    {
        if (!IsApple || !otaGate.Wait(0)) throw new IOException(L.T("当前无法选择更新线路"));
        try
        {
            if (AppleRouteSelected || ota.Phase != "choosing" || appleChoices.FirstOrDefault(p => p.Id == source) is not {} choice)
                throw new IOException(L.T("请先检测线路。已确认的线路需通过备用方式手动切换"));
            if (!await host.ConfirmAppleRouteAsync(source)) return new { ok = false };
            await SaveSettingsAsync(("beta", source));
            ota = choice.Result;
            appleChoices = [];
            return new { ok = true };
        }
        finally { otaGate.Release(); }
    }
    private async Task<object> ChangeAppleRouteAsync(string source)
    {
        if (!AppleRouteSelected || source is not ("github" or "gitee") || !otaGate.Wait(0))
            throw new IOException(L.T("请等待当前更新操作完成"));
        var previous = ota;
        try
        {
            if (source == settings.UpdateSource) return new { ok = true };
            if (!await host.ConfirmAppleRouteAsync(source)) return new { ok = false };
            ota = new("checking", L.T("正在验证新线路…"));
            var next = await serverUpdates.CheckAltStoreAsync(host.Platform, life.Token, source);
            if (next.Release is not {} release)
                throw new IOException(L.T("新线路暂不可用或版本过旧，已保留原线路"));
            if (previous.Release is {} old && (Version.Parse(release.Version)<Version.Parse(old.Version) ||
                old.Version==release.Version && (old.Size!=release.Size ||
                !old.Sha256.Equals(release.Sha256,StringComparison.OrdinalIgnoreCase))))
                throw new IOException(L.T("新线路版本落后或校验值不一致，已保留原线路"));
            await SaveSettingsAsync(("beta",source));
            ota=next;
            return new { ok=true };
        }
        catch { ota=previous; throw; }
        finally { otaGate.Release(); }
    }

    private string UpdateRoot=>Path.Combine(host.DataDirectory,"OtaCache");
    private string UpdateFile=>Path.Combine(UpdateRoot,host.Platform=="Android"?"Lantern-Android.apk":"Lantern-Windows.zip");
    private string UpdateReady=>Path.Combine(UpdateRoot,"server-ready.json");

    private void StartStartupUpdateCheck()
    {
        if(!(SupportsServerUpdates||AppleRouteSelected)||ota.Phase=="ready")return;
        var cancel=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        startupUpdateCancel=cancel;
        startupUpdateJob=Task.Run(async()=>
        {
            try
            {
                await Task.Delay(600,cancel.Token);
                await CheckUpdateAsync(automatic:true,cancel.Token);
            }
            catch(OperationCanceledException) when(cancel.IsCancellationRequested) { }
            finally{cancel.Dispose();}
        });
    }

    private async Task StopStartupUpdateCheckAsync()
    {
        try{startupUpdateCancel?.Cancel();}catch(ObjectDisposedException) { }
        await startupUpdateJob.ConfigureAwait(false);
    }

    private async Task InitializeOtaAsync()
    {
        if(!(SupportsServerUpdates||IsApple)||!Directory.Exists(UpdateRoot))return;
        try
        {
            if(IsApple)
            {
                foreach(string file in Directory.EnumerateFiles(UpdateRoot,"server-*.ipa*"))
                    if(file.EndsWith(".ipa.partial",StringComparison.Ordinal)||file.EndsWith(".ipa",StringComparison.Ordinal))
                        DeletePartial(file);
                return;
            }
            // Legacy local-PC packages are not part of the server feed.
            if(host.Platform=="Android")
            {
                File.Delete(Path.Combine(UpdateRoot,"ready.json"));
                File.Delete(Path.Combine(UpdateRoot,"update.apk"));
            }
            foreach(string partial in Directory.EnumerateFiles(UpdateRoot,"server-*"))
                if(partial.EndsWith(".partial",StringComparison.Ordinal)||partial.EndsWith(".apk",StringComparison.Ordinal)||partial.EndsWith(".zip",StringComparison.Ordinal))DeletePartial(partial);
            if(!File.Exists(UpdateReady)||!File.Exists(UpdateFile)){ClearUpdateFiles();return;}
            if(new FileInfo(UpdateReady).Length>32*1024)throw new InvalidDataException(L.T("更新缓存清单过大"));
            var cached=JsonSerializer.Deserialize<ServerRelease>(await File.ReadAllTextAsync(UpdateReady,life.Token),Json);
            if(cached is null||!cached.IsValid()||cached.Platform!=host.Platform||cached.Channel!=settings.UpdateChannel||
                Version.Parse(cached.Version)<=Version.Parse(AppRelease.Version))
            {
                ClearUpdateFiles();
                return;
            }
            await ValidateUpdateAsync(UpdateFile,cached,life.Token);
            ota=new("ready",L.T("已校验的安装包可继续使用"),cached,cached.Size);
        }
        catch(OperationCanceledException) when(life.IsCancellationRequested) { }
        catch(Exception ex) when(ex is InvalidDataException or JsonException or CryptographicException)
        {
            try{ClearUpdateFiles();}
            catch(Exception cleanup) when(cleanup is IOException or UnauthorizedAccessException)
            {ota=new("failed",L.T("无法删除无效的更新缓存"));}
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {ota=new("failed",L.T("暂时无法读取更新缓存，请稍后重试"));}
    }

    private static void DeletePartial(string path)
    {
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }

    private void ClearUpdateFiles()
    {
        File.Delete(UpdateReady);
        File.Delete(UpdateFile);
    }

    private async Task<object> SetUpdateOptionsAsync(string channel,string source)
    {
        if(!SupportsServerUpdates||channel is not ("stable" or "beta")||source is not ("auto" or "github" or "gitee"))
            throw new InvalidDataException(L.T("请选择有效的更新渠道与来源"));
        await StopStartupUpdateCheckAsync();
        if(!otaGate.Wait(0))throw new IOException(L.T("更新操作正在进行"));
        try
        {
            if(ota.Phase=="ready")throw new IOException(L.T("请先安装或删除已校验的安装包"));
            await SaveSettingsAsync((channel,source));
            ota=new();
            return new{ok=true};
        }
        finally{otaGate.Release();}
    }

    private async Task<object> CheckUpdateAsync(bool automatic=false,CancellationToken token=default)
    {
        if(!SupportsServerUpdates&&!IsApple)throw new IOException(L.T("请通过本平台的应用商店查看更新"));
        if(!automatic)await StopStartupUpdateCheckAsync();
        if(!otaGate.Wait(0))return new{ok=false,message=L.T("更新操作正在进行")};
        var previous=ota;
        try
        {
            if(ota.Phase=="ready")return new{ok=true,message=L.T("已有已校验安装包")};
            ota=new("checking",IsApple && !AppleRouteSelected ? L.T("正在检测订阅响应和下载表现，最多约 18 秒…") : L.T("正在检查发布服务器"));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(life.Token,token);
            if(IsApple)
            {
                ota = AppleRouteSelected
                    ? await serverUpdates.CheckAltStoreAsync(host.Platform,linked.Token,settings.UpdateSource)
                    : await MeasureAppleRoutesAsync(linked.Token);
                return new{ok=ota.Phase!="failed"};
            }
            int? installedCode=host.Platform=="Android"?host.ApplicationVersionCode:null;
            var check=await serverUpdates.CheckAsync(host.Platform,settings.UpdateChannel,settings.UpdateSource,Version.Parse(AppRelease.Version),installedCode,linked.Token);
            var statuses=check.Sources.Select(p=>new{id=p.Id,status=p.Status}).ToArray();
            if(check.Release is {} release)
                ota=new("available",L.T("发现新版，请阅读更新日志后确认下载"),release,Sources:statuses);
            else if(check.Sources.Any(p=>p.Status=="conflict"))
                ota=new("failed",L.T("各来源的同版安装包校验信息不一致，已暂停下载"),Sources:statuses);
            else if(check.Sources.Any(p=>p.Status=="limited"))
                ota=new("failed",L.T("近期发行记录中未找到该渠道的新版本，可切换来源重试"),Sources:statuses);
            else if(check.Sources.Any(p=>p.Status=="current"))
                ota=new("current",L.T("当前版本已是所选服务器提供的最新版"),Sources:statuses);
            else if(check.Sources.Any(p=>p.Status=="empty"))
                ota=new("idle",L.T("所选渠道暂无发行版"),Sources:statuses);
            else
                ota=new("failed",L.T("暂时无法读取更新服务器，请检查网络后重试"),Sources:statuses);
            return new{ok=ota.Phase!="failed"};
        }
        catch(OperationCanceledException){ota=previous;return new{ok=false};}
        catch(Exception error)when(error is not OutOfMemoryException)
        {
            ota=new("failed",L.T("检查更新未完成，请切换更新源或稍后重试"));
            return new{ok=false,message=ota.Message};
        }
        finally{otaGate.Release();}
    }

    private object StartUpdateDownload(string? appleVersion=null)
    {
        if(!SupportsServerUpdates && !(IsApple && appleVersion is not null))throw new IOException(L.T("请通过 AltStore 更新"));
        if(!otaGate.Wait(0))throw new IOException(L.T("更新操作正在进行"));
        if(ota.Release is not {} release || !(ota.Phase=="available" || IsApple && ota.Phase=="current") ||
            IsApple && (!AppleRouteSelected || release.Version!=appleVersion || release.Platform!=host.Platform ||
                release.Source!=(settings.UpdateSource=="gitee"?"altstore-cn":"altstore")))
        {
            otaGate.Release();
            throw new IOException(L.T("请先检查可用更新"));
        }
        var selected=ota;
        CancelSpeedForTransfer();
        var cancel=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        otaCancel=cancel;
        ota=selected with{Phase="downloading",Message=L.T("正在从服务器下载")};
        string id="ota-"+Guid.NewGuid().ToString("N");
        var job=Task.Run(async()=>
        {
            try{await DownloadUpdateAsync(selected,release,cancel.Token);}
            finally{otaCancel=null;cancel.Dispose();otaGate.Release();}
        });
        outgoing[id]=job;
        _=job.ContinueWith(_=>outgoing.TryRemove(id,out var ignored),TaskScheduler.Default);
        return new{ok=true};
    }

    private async Task DownloadUpdateAsync(OtaView selected,ServerRelease release,CancellationToken token)
    {
        string id=Guid.NewGuid().ToString("N");
        string package=Path.Combine(UpdateRoot,"server-"+id+Path.GetExtension(release.FileName)+".partial");
        string marker=Path.Combine(UpdateRoot,"server-"+id+".json.partial");
        try
        {
            Directory.CreateDirectory(UpdateRoot);
            // Android's package parser expects the APK extension on the file under validation.
            var timer=Stopwatch.StartNew();
            long lastUi=0;
            await serverUpdates.DownloadAsync(release,package,completed=>
            {
                long now=timer.ElapsedMilliseconds;
                if(now-lastUi<170&&completed!=release.Size)return;
                lastUi=now;
                ota=selected with{Phase="downloading",Message=L.T("正在从服务器下载"),Completed=completed,
                    Speed=completed/Math.Max(.2,timer.Elapsed.TotalSeconds)};
            },token);
            ota=selected with{Phase="verifying",Message=L.T("正在验证安装包"),Completed=release.Size};
            string verified=Path.ChangeExtension(package,null);
            try
            {
                File.Move(package,verified);
                if(IsApple)
                {
                    token.ThrowIfCancellationRequested();
                    string location=host.SaveApplePackage(verified,release.Version);
                    ota=selected with{Outcome="saved",Message=L.T("IPA 已校验，已存入 ")+location,Completed=release.Size,Speed=0};
                    return;
                }
                if(host.Platform=="Android")await host.ValidateUpdateAsync(verified,release);
                await File.WriteAllTextAsync(marker,JsonSerializer.Serialize(release,Json),token);
                token.ThrowIfCancellationRequested();
                File.Move(verified,UpdateFile,true);
                File.Move(marker,UpdateReady,true);
            }
            finally{DeletePartial(verified);}
            ota=selected with{Phase="ready",Message=L.T("安装包已校验，可稍后使用"),Completed=release.Size,Speed=0};
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or HttpRequestException or CryptographicException or UnauthorizedAccessException or OperationCanceledException)
        {
            ota=selected with{Outcome="interrupted",Message=ex is OperationCanceledException?L.T("下载已取消，可以重试"):
                ex is CryptographicException or InvalidDataException?L.T("校验失败，请重新检查更新或切换来源"):L.T("下载失败，请检查网络或存储空间"),
                Completed=0,Speed=0};
        }
        finally{DeletePartial(package);DeletePartial(marker);}
    }

    private async Task ValidateUpdateAsync(string file,ServerRelease release,CancellationToken token)
    {
        await release.VerifyFileAsync(file,token);
        if(host.Platform=="Android")await host.ValidateUpdateAsync(file,release);
    }

    private async Task<object> InstallUpdateAsync()
    {
        if(!SupportsServerUpdates||!otaGate.Wait(0))throw new IOException(L.T("更新操作正在进行"));
        try
        {
            if(ota is not {Phase:"ready",Release:{} release})throw new IOException(L.T("没有已校验的更新包"));
            if(host.Platform=="Android"&&!host.CanInstallUpdates)
            {
                await host.OpenUpdatePermissionAsync();
                return new{ok=true,message=L.T("授权后返回更新中心，再点击安装")};
            }
            await ValidateUpdateAsync(UpdateFile,release,life.Token);
            if(host.Platform=="Windows")
            {
                if(tasks.Values.Any(task=>task.State is "connecting" or "transferring" or "paused" or "saving" or "queued" or "waiting"))
                    throw new IOException(L.T("请先结束进行中的传输，再安装更新"));
                await host.InstallWindowsUpdateAsync(UpdateFile,release);
                return new{ok=true,message=L.T("请在 Windows 更新窗口中确认")};
            }
            await host.InstallUpdateAsync(UpdateFile);
            return new{ok=true,message=L.T("请在系统安装界面确认")};
        }
        finally{otaGate.Release();}
    }
}

