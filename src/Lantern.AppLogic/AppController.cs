using L = Lantern.Core.UiText;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using Lantern.Core;
namespace Lantern.AppLogic;

public record PickedFile(SourceFile Source, string? Preview, string? LocalPath=null);
public interface IPlatformHost
{
    string Platform { get; }
    string DataDirectory { get; }
    string DeviceName { get; }
    string? DeviceModel => null;
    string SystemTheme => "dark";
    double SystemFontScale => 1;
    Func<IReadOnlyList<LanInterface>>? NetworkInterfaces => null;
    bool UseUdpDiscovery => true;
    object? TransferNotificationStatus => null;
    LanConnectionStatus ConnectionStatus => LanConnectionStatus.Unknown;
    Task OpenNetworkSettingsAsync()=>Task.CompletedTask;
    Task<bool> ConfirmAppleRouteAsync(string source) => Task.FromResult(false);
    Task OpenAltStoreAsync(string source, string? version, bool copyOnly = false)=>Task.FromException(new IOException(L.T("请在 iPhone 或 iPad 上使用 AltStore")));
    string SaveApplePackage(string verifiedFile, string version)=>throw new IOException(L.T("无法保存 IPA"));
    string RestoreReceivedFolder(string folder)=>folder;
    Task ExportReceivedFileAsync(string file)=>Task.FromException(new IOException(L.T("此设备不支持系统文件导出")));
    string TransferInbox => Path.Combine(DataDirectory,"Inbox");
    string ReceiveLocation => Path.Combine(DataDirectory,"Inbox");
    bool CanReceive => true;
    ISecretStore Secrets { get; }
    Task<IReadOnlyList<PickedFile>> PickAsync();
    Task<IReadOnlyList<PickedFile>> RestoreSourcesAsync(IReadOnlyList<string> paths)=>PickAsync();
    Task OpenFolderAsync(string folder);
    Task<string?> ThumbnailAsync(string file, string mime);
    Task ChooseReceiveFolderAsync()=>Task.CompletedTask;
    Task ResetReceiveFolderAsync()=>Task.CompletedTask;
    Task<string> PublishReceivedAsync(string folder,CancellationToken ct)=>Task.FromResult(folder);
    Task DeleteReceivedAsync(string folder)=>Task.FromException(new IOException(L.T("此平台暂不支持删除文件")));
    Task OpenLocalFileAsync(string file,bool reveal,bool received)=>Task.FromException(new IOException(L.T("此平台不支持此操作")));
    Task<Stream> OpenReceivedPreviewAsync(string path, CancellationToken token) => Task.FromResult<Stream>(DocumentPreview.OpenLocal(path));
    int ApplicationVersionCode=>AppRelease.AndroidCode;
    Task ValidateUpdateAsync(string file,ServerRelease manifest)=>Task.FromException(new IOException(L.T("此平台不支持安装更新")));
    Task InstallUpdateAsync(string file)=>Task.FromException(new IOException(L.T("此平台不支持安装更新")));
    Task InstallWindowsUpdateAsync(string file,ServerRelease release)=>Task.FromException(new IOException(L.T("此平台不支持安装 Windows 更新")));
    bool CanInstallUpdates=>false;
    Task OpenUpdatePermissionAsync()=>Task.FromException(new IOException(L.T("此平台不支持安装权限设置")));
    Task CopyLocalFileAsync(string file,bool received)=>Task.FromException(new IOException(L.T("此平台不支持复制文件")));
    Task DeleteLocalFileAsync(string file)=>Task.FromException(new IOException(L.T("此平台不支持此操作")));
}
public sealed class UiFile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Mime { get; set; } = "";
    public long Size { get; set; }
    public long Completed { get; set; }
    public string? Preview { get; set; }
    public string? LocalPath { get; set; }
    public bool Deleted { get; set; }
}
public sealed class UiTask
{
    public string? BatchId { get; set; }
    public string Kind { get; set; } = "files";
    public string? ChatText { get; set; }
    public string ConversationKey { get; set; } = "";
    public string Id { get; set; } = "";
    public string PeerId { get; set; } = "";
    public string Peer { get; set; } = "";
    public string Name { get; set; } = "";
    public string Direction { get; set; } = "";
    public string State { get; set; } = "connecting";
    public long Total { get; set; }
    public long Completed { get; set; }
    public double Speed { get; set; }
    public string Created { get; set; } = "";
    public string? Message { get; set; }
    public string? Folder { get; set; }
    public List<UiFile> Files { get; set; } = [];
    internal UiFile? ProgressFile { get; set; }
}
public sealed class AppSettings
{
    public string UpdateSource { get; set; } = "auto";
    public string UpdateChannel { get; set; } = "stable";
    public string Theme { get; set; } = "system";
    public string Accent { get; set; } = "jade";
    public int UiScale { get; set; } = 100;
    public int FontScale { get; set; } = 100;
    public bool ShowDeviceSecurityHint { get; set; }
    public bool ShowSidebarSecurityHint { get; set; }
    public bool Discoverable { get; set; } = true;
    public bool AutoAccept { get; set; } = true;
    public string Language { get; set; } = L.Default;
    public int PreferencesVersion { get; set; }
    public bool AllowFileDrop { get; set; } = true;
    public bool Thumbnails { get; set; } = true;
    public bool History { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool TransferNotifications { get; set; } = true;
    public bool XiaomiIsland { get; set; }
    public bool NotificationDetails { get; set; }
    public bool WindowsNotifications { get; set; } = true;
    public bool WindowsTaskbarProgress { get; set; } = true;
    public int ChunkBytes { get; set; } = 1048576;
    public int LimitMiB { get; set; }

    internal AppSettings WithUpdateOptions(string channel, string source)
    {
        var snapshot = (AppSettings)MemberwiseClone();
        snapshot.UpdateChannel = channel;
        snapshot.UpdateSource = source;
        return snapshot;
    }
}
public sealed partial class AppController(IPlatformHost host,ServerUpdateClient? updateClient=null) : IAsyncDisposable
{
    public string ThemePreference => settings.Theme;
    public bool AllowFileDrop => settings.AllowFileDrop;
    public bool WindowsNotifications => settings.WindowsNotifications;
    public bool WindowsTaskbarProgress => settings.WindowsTaskbarProgress;
    // Only native pickers and native dropped-file objects may supply this list.
    public object SelectNativeFiles(IReadOnlyList<PickedFile> files,bool append=false)
    {
        lock(selectionGate)
        {
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next=(append?selection.Concat(files):files).Where(f=>f.LocalPath is null||paths.Add(f.LocalPath)).ToArray();
        if(next.Length>Transfers.MaxFiles)throw new IOException(L.T("一次最多选择 1000 个文件"));
        selection=next;selectionId=Guid.NewGuid().ToString("N");
        return SelectionResult(selection);
        }
    }
    public int InterfaceScale => new[] {90,100,110,125,150}.Contains(settings.UiScale)?settings.UiScale:100;
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ConcurrentDictionary<string, UiTask> tasks = new();
    private readonly ConcurrentDictionary<string, byte> sessionTasks = new();
    private readonly ConcurrentDictionary<string, (TransferControl Control, CancellationTokenSource Cancel)> controls = new();
    private readonly ConcurrentDictionary<string, (TransferOffer Offer, TaskCompletionSource<bool> Answer)> pending = new();
    private readonly ConcurrentDictionary<string, Task> outgoing = new();
    private readonly ConcurrentDictionary<string,IReadOnlyList<PickedFile>> retrySources=new();
    private readonly SemaphoreSlim sendSlots = new(4), saveGate = new(1), receivedGate=new(1);
    private readonly CancellationTokenSource life = new();
    private int disposed;
    private readonly object taskGate = new();
    private UiTask[]? orderedTasks;
    private IReadOnlyList<PickedFile> selection = [];
    private DeviceIdentity me = null!;
    private TrustStore trust = null!;
    private LanService service = null!;
    private AppSettings settings = new();
    // Capture text and purpose atomically so presentation never depends on a translated prefix.
    private sealed record DisplayNotice(string Text,string Kind);
    private volatile DisplayNotice? currentNotice;
    private string? notice { set => currentNotice=value is null?null:new(value,"info"); }
    private (long Time,string Text) addressSnapshot;
    private static string OfflineReason=>L.T("对方设备已离线，传输已中断");
    private (string Code, DateTimeOffset Expires)? pairCode;
    private string Inbox => host.TransferInbox;
    private string HistoryPath => Path.Combine(host.DataDirectory, "history.json");
    public async Task InitializeAsync(int port=LanService.DefaultPort)
    {
        Directory.CreateDirectory(host.DataDirectory);
        InitializeDiagnostics();
        string? id = await host.Secrets.GetAsync("lantern.identity");
        if (id is null)
        {
            id = Guid.NewGuid().ToString("N");
            await host.Secrets.SetAsync("lantern.identity", id);
        }
        var name = host.DeviceName;
        me = new(id, name[..Math.Min(name.Length,80)], host.Platform);
        trust = new TrustStore(host.Secrets);
        releaseUnseen=await host.Secrets.GetAsync("lantern.release.seen")!=AppRelease.Version;
        try { settings = JsonSerializer.Deserialize<AppSettings>(await File.ReadAllTextAsync(Path.Combine(host.DataDirectory, "settings.json")), Json) ?? new(); } catch (Exception ex) when (ex is IOException or JsonException) { }
        L.Select(settings.Language);
        settings.Language=L.Code;
        if(settings.PreferencesVersion<1)
        {
            settings.AutoAccept=true;settings.ShowDeviceSecurityHint=false;settings.ShowSidebarSecurityHint=false;settings.XiaomiIsland=false;settings.PreferencesVersion=1;
            await SaveSettingsAsync();
        }
        if (settings.History && !File.Exists(EncryptedHistoryPath))
        {
            try
            {
                var history = JsonSerializer.Deserialize<List<UiTask>>(await File.ReadAllTextAsync(HistoryPath), Json) ?? [];
                RestoreTasks(history);
            }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        await InitializeChatHistoryAsync();
        DiscoveryModel = LocalServiceIdentity.CleanModel(host.DeviceModel);
        service = new LanService(me, trust, host.NetworkInterfaces) { DiscoveryLabel=LocalServiceIdentity.WithModel(me,DiscoveryModel).Name,
            UseUdpDiscovery=host.UseUdpDiscovery, Discoverable = settings.Discoverable, Incoming = IncomingAsync, ConfirmPairing=ConfirmPairingAsync };
        service.Paired += OnPaired;
        service.PairCodeRequested += RequestCodeDisplay;
        service.Error += message => notice = message;
        service.PeerUnavailable += id=>_=CheckInterruptedTransfers(id);
        service.Start(port);
        await InitializeOtaAsync();
        StartStartupUpdateCheck();
    }
    public DeviceIdentity LocalIdentity => me;
    public string? DiscoveryModel { get; private set; }
    public int ListeningPort => service.Port;
    public void ResumeListening()=>service.ResumeListening();
    public string LocalAddress => Addresses();
    public bool IsDiscoverable => settings.Discoverable;
    private int discoveryRefresh;
    public int DiscoveryRefresh=>Volatile.Read(ref discoveryRefresh);
    public void ObserveLocalService(DeviceIdentity identity,string address,int port) => service.Observe(new(identity,address,port,DateTimeOffset.UtcNow));
    public async Task<object> GetStateAsync(bool includeThumbnailData = true)
    {
        var remembered = await trust.ListAsync();
        var savedById = new Dictionary<string,TrustedDevice>(StringComparer.Ordinal);
        foreach (var device in remembered) savedById[device.Identity.Id] = device;
        var nearby = service.Nearby.ToArray().ToDictionary(pair=>pair.Key,pair=>pair.Value,StringComparer.Ordinal);
        var activePeers = new HashSet<string>();
        foreach (var id in controls.Keys)
            if (tasks.TryGetValue(id, out var task) && task.State is "transferring" or "paused" or "saving")
                activePeers.Add(task.PeerId);
        var ids = savedById.Keys.Concat(nearby.Keys).Distinct(StringComparer.Ordinal);
        var devices = ids.Select(id =>
        {
            var saved = savedById.GetValueOrDefault(id);
            var found = nearby.GetValueOrDefault(id);
            var identity = saved?.Identity ?? found!.Identity;
            var presence=service.Presence(id);
            if(saved!=null&&presence=="discovered")presence="checking";
            bool online=saved==null?presence!="offline":presence=="online";
            bool transferring=online&&activePeers.Contains(id);
            string connectionLabel=transferring?L.T("正在传输"):presence switch
            {
                "checking"=>L.T("正在验证身份"),"online"=>L.T("在线 · 已验证"),"discovered"=>L.T("等待配对"),_=>L.T("离线")
            };
            return new { id, connectionLabel, conversationKey = saved is null ? "" : ConversationKey(saved), name = identity.Name, platform = identity.Platform, address = found?.Address, port = found?.Port ?? LanService.DefaultPort,
                online, status=transferring?"transferring":presence, trusted = saved is not null, pairedAt = saved?.PairedAt.ToLocalTime().ToString("yyyy-MM-dd"), fingerprint = id };
        }).OrderByDescending(d=>d.online).ThenBy(d=>d.name,StringComparer.OrdinalIgnoreCase).ThenBy(d=>d.id).ToArray();
        var pairingState=PairSnapshot();
        UiTask[] snapshot = GetOrderedTasks();
        // Native source paths are persisted locally, never exposed through the page bridge.
        bool thumbnails = settings.Thumbnails;
        var banner=currentNotice;
        var currentUpdate=ota;
        var currentTest=speedTest;
        var visibleTasks=snapshot.Select(t=>new{t.Id,t.BatchId,t.Kind,t.ChatText,t.ConversationKey,t.PeerId,t.Peer,Name=t.Kind=="text"?L.T("文字消息"):t.Files.Count<2?t.Name:t.Direction=="send"?L.F($"文件分享 · {t.Files.Count} 个文件"):L.F($"收到文件 · {t.Files.Count} 个文件"),t.Direction,t.State,t.Total,t.Completed,t.Speed,t.Created,Message=t.State=="failed"&&!string.IsNullOrEmpty(t.Message)?L.Error(t.Message):L.Status(t.Message),t.Folder,files=t.Files.Select(f=>new{f.Id,f.Name,f.Mime,f.Size,f.Completed,
            preview=includeThumbnailData&&thumbnails&&!f.Deleted?f.Preview:null,hasPreview=thumbnails&&!f.Deleted&&f.Preview is {Length:>0 and <=MaxThumbnailCharacters},
            f.Deleted,canOpen=!f.Deleted&&(t.Direction=="send"?f.LocalPath is not null:t.Folder is not null)})});
        return new { mode = "native", version=AppRelease.Version, sendTargetLimit=MaxSendTargets, releaseNotes=new{version=AppRelease.Version,notes=AppRelease.LocalNotes,showOnStartup=releaseUnseen},
            ota=currentUpdate with { Message=L.Status(currentUpdate.Message),Release=currentUpdate.Release is {} release?release with {Notes=L.Notes(release.Notes,release.Version)}:null },
            canInstallUpdates=host.CanInstallUpdates, speedTest=currentTest with {Message=L.Status(currentTest.Message)}, self = me, systemTheme = host.SystemTheme, systemFontScale = host.SystemFontScale, address = Addresses(), port = service.Port, inbox = host.ReceiveLocation, settings, transferNotifications = host.TransferNotificationStatus, connection = host.ConnectionStatus, devices, tasks = visibleTasks,
            pending = pending.Select(p => new { id = p.Key, peer = p.Value.Offer.Sender.Name, count = p.Value.Offer.Files.Length, total = p.Value.Offer.Total }).ToArray(),
            pairingRequests=pairingRequests.Values.Select(p=>new{id=p.Id,peer=p.Challenge.Peer,verificationCode=p.Challenge.VerificationCode,outgoing=p.Challenge.Outgoing,expires=p.Expires,answered=p.Answer.Task.IsCompleted,accepted=p.Answer.Task.IsCompletedSuccessfully&&p.Answer.Task.Result}).ToArray(),
            pairingBusy=pairingOperation is {IsCompleted:false},
            pairCode=pairingState.Code,pairSuccess=pairingState.Success,pairInvitation=pairingState.Invite,notice=banner?.Text,noticeKind=banner?.Kind };
    }
    // Created is assigned before a task is registered. Progress changes keep the same ordering.
    private UiTask[] GetOrderedTasks()
    {
        lock (taskGate)
            return orderedTasks ??= tasks.Values.OrderByDescending(t => t.Created, StringComparer.Ordinal).ToArray();
    }

    private void RestoreTasks(IEnumerable<UiTask> history)
    {
        lock (taskGate)
        {
            tasks.Clear();
            foreach (var task in history)
            {
                if (task.Direction == "receive" && task.Folder is not null)
                    task.Folder = host.RestoreReceivedFolder(task.Folder);
                tasks[task.Id] = task;
            }
            orderedTasks = null;
        }
    }

    private void StoreTask(UiTask task)
    {
        lock (taskGate)
        {
            tasks[task.Id] = task;
            orderedTasks = null;
        }
    }

    private void RemoveTask(string id)
    {
        lock (taskGate)
            if (tasks.TryRemove(id, out _)) orderedTasks = null;
    }

    private const int MaxThumbnailCharacters = 512 * 1024;

    private object ReadThumbnails(JsonElement items)
    {
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 8)
            throw new IOException(L.T("一次最多请求 8 张缩略图"));

        var thumbnails = new List<object>();
        if (settings.Thumbnails)
        {
            foreach (var item in items.EnumerateArray())
            {
                var taskId = item.GetProperty("taskId").GetString();
                var fileId = item.GetProperty("fileId").GetString();
                if (taskId is null || fileId is null || !tasks.TryGetValue(taskId, out var task)) continue;
                var file = task.Files.FirstOrDefault(f => f.Id == fileId);
                if (file is { Deleted: false, Preview: { Length: > 0 and <= MaxThumbnailCharacters } source })
                    thumbnails.Add(new { taskId, fileId, source });
            }
        }
        return new { ok = true, thumbnails };
    }
    private string Addresses()
    {
        lock (addressGate)
        {
            long now = Environment.TickCount64;
            if (addressSnapshot.Text is not null && now - addressSnapshot.Time < 2000) return addressSnapshot.Text;
            addressSnapshot = (now, ReadAddress());
            return addressSnapshot.Text;
        }
    }
    private readonly object addressGate = new();
    private string ReadAddress()
    {
        try
        {
            if(host.NetworkInterfaces is {} interfaces)return interfaces().Select(i=>i.Address).FirstOrDefault(ip=>LocalNetwork.IsPrivate(ip)&&!IPAddress.IsLoopback(ip))?.ToString()??L.T("等待网络");
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .FirstOrDefault(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && LocalNetwork.IsPrivate(ip) && !IPAddress.IsLoopback(ip))?.ToString() ?? L.T("等待网络");
        }
        catch { return L.T("请检查网络连接"); }
    }
    public async Task<object> DispatchAsync(JsonElement command)
    {
        try
        {
            string type = command.GetProperty("type").GetString()!;
            string Text(string key) => command.GetProperty(key).GetString() ?? "";
            switch (type)
            {
                case "speed-test-start": return await StartSpeedTestAsync(Text("peerId"));
                case "speed-test-cancel": return CancelSpeedTest(Text("id"));
                case "chat-send": return await SendChatAsync(Text("peerId"),Text("text"));
                case "chat-retry": return await RetryChatAsync(Text("id"));
                case "release-seen": await AcknowledgeReleaseAsync();return new{ok=true};
                case "ota-options": return await SetUpdateOptionsAsync(Text("channel"),Text("source"));
                case "ota-check": return await CheckUpdateAsync();
                case "altstore-choose": return await ChooseAppleRouteAsync(Text("source"));
                case "altstore-change": return await ChangeAppleRouteAsync(Text("source"));
                case "altstore-copy":
                case "altstore-source":
                    if(!AppleRouteSelected) throw new IOException(L.T("请先确认更新线路"));
                    await host.OpenAltStoreAsync(settings.UpdateSource, null, type=="altstore-copy");
                    if(type=="altstore-copy")return new{ok=true,message=L.T("已复制 AltStore 订阅链接")};
                    break;
                case "altstore-install":
                    if(!AppleRouteSelected || ota is not { Phase:"available", Release:{} appleRelease })
                        throw new IOException(L.T("请先检查可用更新"));
                    await host.OpenAltStoreAsync(settings.UpdateSource, appleRelease.Version);
                    break;
                case "ota-download": return StartUpdateDownload();
                case "apple-save-ipa":
                    if(!IsApple || !command.TryGetProperty("confirmed",out var save) || save.ValueKind!=JsonValueKind.True)
                        throw new IOException(L.T("请手动选择下载 IPA"));
                    return StartUpdateDownload(Text("version"));
                case "ota-install": return await InstallUpdateAsync();
                case "ota-install-permission":
                    await host.OpenUpdatePermissionAsync();
                    return new{ok=true};
                case "ota-cancel": try{otaCancel?.Cancel();}catch(ObjectDisposedException){}return new{ok=true};
                case "ota-clear":
                    await StopStartupUpdateCheckAsync();
                    if(!SupportsServerUpdates||!otaGate.Wait(0))throw new IOException(L.T("更新操作正在进行"));
                    try{ClearUpdateFiles();ota=new();return new{ok=true,message=L.T("更新缓存已删除")};}finally{otaGate.Release();}
                case "refresh-devices":
                    lock (addressGate) addressSnapshot = default;
                    Interlocked.Increment(ref discoveryRefresh);
                    service.RefreshDiscovery();return new{ok=true,message=L.T("正在刷新附近设备与在线状态")};
                case "ready": return new { ok = true };
                case "invite-pairing":
                    try{await service.InviteAsync(Text("id"),life.Token);}
                    catch(Exception ex)when(ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException)
                    {return new{ok=true,invited=false};}
                    return new{ok=true,invited=true};
                case "open-pairing":return OpenCode(command.TryGetProperty("invitation",out var invite)?invite.GetString():null);
                case "close-pairing": CancelPairing(); break;
                case "pair-decision":return AnswerPairing(Text("id"),command.GetProperty("accept").GetBoolean());
                case "pair":
                {
                    string address = Text("address"), code = Text("code");
                    return BeginPairing(address,code,command.TryGetProperty("port",out var targetPort)?targetPort.GetInt32():LanService.DefaultPort,
                        command.TryGetProperty("expectedId",out var expectedId)?expectedId.GetString():null);
                }
                case "reconnect-device":
                {
                    string id=Text("id"), address=Text("address");
                    if(await trust.FindAsync(id) is null)throw new IOException(L.T("找不到已配对的设备，请先完成配对"));
                    int port=command.TryGetProperty("port",out var targetPort)?targetPort.GetInt32():LanService.DefaultPort;
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(6));
                    var connection=await service.ConnectAsync(address,port,null,id,timeout.Token);
                    await using(connection.Channel)await connection.Channel.SendJsonAsync(new{PairOnly=true},timeout.Token);
                    return new{ok=true,message=L.T("已验证设备身份，连接成功")};
                }
                case "pick":
                    return SelectNativeFiles(await host.PickAsync());
                case "prepare-retry":
                {
                    string id=Text("id");
                    if(!tasks.TryGetValue(id,out var original)||original.State!="failed"||original.Direction!="send"||controls.ContainsKey(id))throw new IOException(L.T("只能重试已结束的失败发送任务"));
                    if(await trust.FindAsync(original.PeerId) is null)throw new IOException(L.T("设备信任已移除，请重新配对后发送"));
                    IReadOnlyList<PickedFile> files;
                    if(!retrySources.TryGetValue(id,out files!))
                    {
                        var paths=original.Files.Select(f=>f.LocalPath).ToArray();
                        files=host.Platform=="Windows"&&paths.Length>0&&paths.All(p=>p is not null)?await host.RestoreSourcesAsync(paths.Select(p=>p!).ToArray()):await host.PickAsync();
                    }
                    if(files.Count==0)return new{ok=false,message=L.T("未选择源文件，原失败记录保留")};
                    if(original.Files.Count>0&&(files.Count!=original.Files.Count||files.Where((f,i)=>f.Source.Name!=original.Files[i].Name||f.Source.Size!=original.Files[i].Size).Any()))throw new IOException(L.T("源文件已变化，请重新选择原文件；发送其他内容请新建任务"));
                    // Re-open handles before offering a retry; expired URI grants and missing
                    // files must not silently create another doomed task.
                    foreach(var file in files){await using var stream=await file.Source.OpenRead();if(!stream.CanRead||(stream.CanSeek&&stream.Length!=file.Source.Size))throw new IOException(L.T("源文件已变化或不可读，请重新选择文件发送"));}
                    lock(selectionGate){selection=files;selectionId=Guid.NewGuid().ToString("N");}service.RefreshDiscovery();
                    return new{ok=true,peerId=original.PeerId,selectionId,selection=files.Select((f,i)=>new{id=i.ToString(),name=f.Source.Name,size=f.Source.Size,mime=f.Source.Mime,preview=f.Preview}).ToArray(),message=L.T("已准备重试，请确认文件和目标设备；将从头创建新任务")};
                }
                case "send":
                    return await QueueSendAsync(command);
                case "decision":
                    if (pending.TryGetValue(Text("id"), out var answer)) answer.Answer.TrySetResult(command.GetProperty("accept").GetBoolean()); break;
                case "pause":
                    string taskId = Text("id");
                    lock (taskGate)
                    {
                        if (!tasks.TryGetValue(taskId, out var task) || task.State is not ("transferring" or "paused") ||
                            !controls.TryGetValue(taskId, out var transfer))
                            return new { ok = false, message = L.T("当前任务阶段无法暂停或继续") };
                        if (transfer.Control.IsPaused) transfer.Control.Resume(); else transfer.Control.Pause();
                        task.State = transfer.Control.IsPaused ? "paused" : "transferring";
                        task.Speed = 0;
                    }
                    break;
                case "cancel": if (controls.TryGetValue(Text("id"), out var cancel)) cancel.Cancel.Cancel(); break;
                case "forget":
                    CancelSpeedForPeer(Text("id"));
                    foreach (var task in tasks.Values.Where(t => t.PeerId == Text("id"))) if (controls.TryGetValue(task.Id, out var c)) c.Cancel.Cancel();
                    await trust.ForgetAsync(Text("id"));service.ForgetPresence(Text("id"));
                    return new { ok = true, message = L.T("已撤销设备信任") };
                case "open-folder":
                    if (tasks.TryGetValue(Text("id"), out var open) && open.Folder is not null &&
                        (host.Platform!="Android" || open.Direction=="receive"&&open.State=="completed"))
                        await host.OpenFolderAsync(open.Folder);
                    else throw new IOException(L.T("接收文件夹不存在")); break;
                case "choose-receive-folder": await host.ChooseReceiveFolderAsync();break;
                case "reset-receive-folder": await host.ResetReceiveFolderAsync();break;
                case "preview-thumbnails": return ReadThumbnails(command.GetProperty("items"));
                case "preview-document": return await PreviewDocumentAsync(Text("id"), Text("fileId"));
                case "preview-selection": return await PreviewSelectionAsync(Text("selectionId"), Text("fileId"));
                case "copy-file":
                case "open-file":
                case "export-apple-file":
                case "reveal-file":
                {
                    bool supported=IsApple ? type is "open-file" or "export-apple-file"
                        : host.Platform=="Android" ? type=="open-file" : host.Platform=="Windows" && type!="export-apple-file";
                    if(!supported||!tasks.TryGetValue(Text("id"),out var task))throw new IOException(L.T("任务不存在"));
                    if(host.Platform=="Android"&&task.Direction!="receive")throw new IOException(L.T("请从文件管理器打开原文件"));
                    var file=task.Files.FirstOrDefault(f=>f.Id==Text("fileId"))??throw new IOException(L.T("文件不存在"));
                    if(file.Deleted||!IsFinished(task.State)||controls.ContainsKey(task.Id))throw new IOException(L.T("文件尚不可打开"));
                    if(task.Direction=="receive" && task.State!="completed")throw new IOException(L.T("文件尚未通过接收校验"));
                    if(type=="export-apple-file")
                    {
                        if(task.Direction!="receive")throw new IOException(L.T("请选择收到的文件"));
                        await host.ExportReceivedFileAsync(ResolveLocalFile(task,file));
                        break;
                    }
                    if(type=="copy-file"){await host.CopyLocalFileAsync(ResolveLocalFile(task,file),task.Direction=="receive");return new{ok=true,message=L.T("文件已复制，可在文件夹中粘贴")};}
                    await host.OpenLocalFileAsync(ResolveLocalFile(task,file),type=="reveal-file",task.Direction=="receive");break;
                }
                case "delete-file":
                {
                    await receivedGate.WaitAsync(life.Token);
                    try{
                        if(!command.TryGetProperty("confirmed",out var confirmation)||!confirmation.GetBoolean())throw new IOException(L.T("删除文件需要确认"));
                        if(host.Platform is not ("Windows" or "iOS" or "iPadOS")||!tasks.TryGetValue(Text("id"),out var task)||task.Direction!="receive"||!IsFinished(task.State)||controls.ContainsKey(task.Id))throw new IOException(L.T("当前任务不能删除文件"));
                        var file=task.Files.FirstOrDefault(f=>f.Id==Text("fileId"))??throw new IOException(L.T("文件不存在"));
                        if(file.Deleted)throw new IOException(L.T("文件已删除"));
                        await host.DeleteLocalFileAsync(ResolveLocalFile(task,file));file.Deleted=true;file.Preview=null;
                        await SaveHistoryAsync();return new{ok=true,message=L.T("接收文件已删除，记录保留")};
                    }finally{receivedGate.Release();}
                }
                case "delete-records":
                {
                    if(!command.TryGetProperty("confirmed",out var confirmation)||confirmation.ValueKind!=JsonValueKind.True)throw new IOException(L.T("删除记录需要确认"));
                    var ids=command.GetProperty("ids").EnumerateArray().Select(x=>x.GetString()??"").Distinct(StringComparer.Ordinal).ToArray();
                    if(ids.Length is <1 or >500)throw new IOException(L.T("请选择 1–500 条记录"));
                    await receivedGate.WaitAsync(life.Token);
                    try{
                        var selectedTasks=ids.Select(id=>tasks.TryGetValue(id,out var task)?task:throw new IOException(L.T("记录已发生变化，请重新选择"))).ToArray();
                        foreach(var task in selectedTasks){
                            if(!IsFinished(task.State)||controls.ContainsKey(task.Id))throw new IOException(L.T("进行中的任务不能删除记录"));
                            if(host.Platform=="Android"&&task.Direction=="receive"&&task.Folder is not null&&!task.Folder.StartsWith("lantern-public:",StringComparison.Ordinal))throw new IOException(L.T("请先导出或删除旧版接收文件"));
                        }
                        foreach(var task in selectedTasks){RemoveTask(task.Id);retrySources.TryRemove(task.Id,out _);}
                        await SaveHistoryAsync();return new{ok=true,count=selectedTasks.Length,message=L.F($"已删除 {selectedTasks.Length} 条记录，文件保留")};
                    }finally{receivedGate.Release();}
                }
                case "delete-record":
                {
                    await receivedGate.WaitAsync(life.Token);
                    try{
                        if(!command.TryGetProperty("confirmed",out var confirmation)||!confirmation.GetBoolean())throw new IOException(L.T("删除记录需要确认"));
                        if(!tasks.TryGetValue(Text("id"),out var task)||!IsFinished(task.State)||controls.ContainsKey(task.Id))throw new IOException(L.T("进行中的任务不能删除记录"));
                        if(host.Platform=="Android"&&task.Direction=="receive"&&task.Folder is not null&&!task.Folder.StartsWith("lantern-public:",StringComparison.Ordinal))throw new IOException(L.T("请先导出或删除旧版接收文件"));
                        RemoveTask(task.Id);retrySources.TryRemove(task.Id,out _);await SaveHistoryAsync();return new{ok=true,message=L.T("传输记录已删除，文件保留")};
                    }finally{receivedGate.Release();}
                }
                case "export-received":
                    await receivedGate.WaitAsync(life.Token);
                    try{
                    if(!tasks.TryGetValue(Text("id"),out var export)||export.Direction!="receive"||export.State!="completed"||export.Folder is null)throw new IOException(L.T("没有可导出的接收文件"));
                    string oldFolder=export.Folder;
                    export.Folder=await host.PublishReceivedAsync(oldFolder,life.Token);await SaveHistoryAsync();
                    if(host.Platform=="Android"&&oldFolder!=export.Folder)await host.DeleteReceivedAsync(oldFolder);
                    export.Message=L.T("已保存至 ")+host.ReceiveLocation;return new {ok=true,message=L.T("已保存到手机公开目录")};
                    }finally{receivedGate.Release();}
                case "delete-received":
                    await receivedGate.WaitAsync(life.Token);
                    try{
                    if(!command.TryGetProperty("confirmed",out var confirmed)||!confirmed.GetBoolean())throw new IOException(L.T("删除文件需要确认"));
                    if(!tasks.TryGetValue(Text("id"),out var deletion)||deletion.Direction!="receive"||deletion.Folder is null||controls.ContainsKey(deletion.Id))throw new IOException(L.T("当前任务不能删除文件"));
                    await host.DeleteReceivedAsync(deletion.Folder);deletion.Folder=null;deletion.Message=L.T("接收文件已删除");foreach(var file in deletion.Files){file.Preview=null;file.Deleted=true;}
                    await SaveHistoryAsync();return new {ok=true,message=L.T("已删除此任务接收的文件，传输记录保留")};
                    }finally{receivedGate.Release();}
                case "clear-history":
                    if(HasPrivateAndroidFiles())throw new IOException(L.T("请先将旧版接收文件保存到手机公开目录或删除，再清空记录"));
                    foreach (var item in tasks.Values.Where(t => IsFinished(t.State))){RemoveTask(item.Id);retrySources.TryRemove(item.Id,out _);}
                    await SaveHistoryAsync(); break;
                case "open-network-settings": await host.OpenNetworkSettingsAsync(); break;
                case "diagnostics-read": return GetDiagnostics();
                case "diagnostics-settings": return SetDiagnostics(Text("endpoint"), command.GetProperty("automatic").GetBoolean());
                case "diagnostics-upload": return await UploadDiagnosticsAsync();
                case "setting" when Text("key")=="language":
                    var language = Text("value");
                    if(!L.Supported(language)) throw new InvalidDataException(L.T("不支持的操作"));
                    await SaveSettingsAsync(language:language);
                    break;
                case "setting":
                    if(Text("key")=="history"&&!command.GetProperty("value").GetBoolean()&&HasPrivateAndroidFiles())throw new IOException(L.T("请先导出或删除旧版接收文件，再关闭记录"));
                    ApplySetting(Text("key"), command.GetProperty("value")); service.Discoverable = settings.Discoverable;
                    await SaveSettingsAsync();
                    if (!settings.History)
                    {
                        await saveGate.WaitAsync();
                        try { File.Delete(HistoryPath); File.Delete(HistoryPath + ".tmp"); File.Delete(EncryptedHistoryPath); File.Delete(EncryptedHistoryPath + ".tmp"); }
                        finally { saveGate.Release(); }
                    }
                    else await SaveHistoryAsync(); break;
                default: throw new InvalidDataException(L.T("不支持的操作"));
            }
            return new { ok = true };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { return new { ok = false, message = ex is OperationCanceledException ? L.T("操作已取消或超时") : L.T("操作失败：") + L.Error(ex.Message) }; }
    }
    private readonly SemaphoreSlim settingsGate=new(1);
    private async Task SaveSettingsAsync((string Channel, string Source)? updateOptions = null, string? language = null)
    {
        await settingsGate.WaitAsync();
        try
        {
            var snapshot = updateOptions is { } update
                ? settings.WithUpdateOptions(update.Channel, update.Source)
                : settings;
            if(language != null)
            {
                snapshot=settings.WithUpdateOptions(settings.UpdateChannel,settings.UpdateSource);
                snapshot.Language=language;
            }
            string file = Path.Combine(host.DataDirectory, "settings.json");
            await File.WriteAllTextAsync(file + ".tmp", JsonSerializer.Serialize(snapshot, Json));
            File.Move(file + ".tmp", file, true);
            if(language != null)
            {
                settings.Language=language;
                L.Select(language);
                notice=null;
                lock(addressGate) addressSnapshot=default;
            }
            if (updateOptions.HasValue)
            {
                settings.UpdateChannel = snapshot.UpdateChannel;
                settings.UpdateSource = snapshot.UpdateSource;
            }
        }
        finally { settingsGate.Release(); }
    }
    private void ApplySetting(string key, JsonElement value)
    {
        switch (key)
        {
            case "theme": settings.Theme = value.GetString() is "light" or "dark" or "system" ? value.GetString()! : throw new InvalidDataException("Invalid theme"); break;
            case "accent":
                settings.Accent = value.GetString() is "jade" or "ocean" or "iris" or "berry" or "amber" or "lime"
                    ? value.GetString()! : throw new InvalidDataException(L.T("请选择可用的主题色"));
                break;
            case "uiScale": settings.UiScale = new[] {90,100,110,125,150}.Contains(value.GetInt32())?value.GetInt32():100; break;
            case "fontScale": settings.FontScale = new[] {90,100,110,125,150}.Contains(value.GetInt32())?value.GetInt32():100; break;
            case "discoverable": settings.Discoverable = value.GetBoolean(); break;
            case "autoAccept": settings.AutoAccept = value.GetBoolean(); break;
            case "allowFileDrop": settings.AllowFileDrop = value.GetBoolean(); break;
            case "thumbnails": settings.Thumbnails = value.GetBoolean(); break;
            case "showDeviceSecurityHint": settings.ShowDeviceSecurityHint=value.GetBoolean();break;
            case "showSidebarSecurityHint": settings.ShowSidebarSecurityHint=value.GetBoolean();break;
            case "history": settings.History = value.GetBoolean(); break;
            case "notifications": settings.Notifications = value.GetBoolean(); break;
            case "transferNotifications": settings.TransferNotifications = value.GetBoolean(); break;
            case "xiaomiIsland": settings.XiaomiIsland = value.GetBoolean(); break;
            case "notificationDetails": settings.NotificationDetails = value.GetBoolean(); break;
            case "windowsNotifications": settings.WindowsNotifications = value.GetBoolean(); break;
            case "windowsTaskbarProgress": settings.WindowsTaskbarProgress = value.GetBoolean(); break;
            case "chunkBytes": settings.ChunkBytes = value.GetInt32() == 262144 ? 262144 : 1048576; break;
            case "limitMiB": settings.LimitMiB = new[] { 0, 10, 30, 60 }.Contains(value.GetInt32()) ? value.GetInt32() : 0; break;
            default: throw new InvalidDataException("Unknown setting");
        }
    }
    private void SetManifest(UiTask task, TransferOffer offer, IReadOnlyList<PickedFile>? sources = null)
    {
        lock (taskGate)
        {
            task.Files = offer.Files.Select((f,i) => new UiFile { Id = f.Id, Name = f.Name, Mime = f.Mime, Size = f.Size, Preview = sources?[i].Preview, LocalPath=sources?[i].LocalPath }).ToList();
            task.ProgressFile = null;
        }
    }
    // A heartbeat is a separate TCP connection. Do not tear down a healthy stream
    // when that connection is busy or a network interface is changing.
    private async Task CheckInterruptedTransfers(string peer)
    {
        var token=life.Token;
        try
        {
            while(!token.IsCancellationRequested&&service.Presence(peer)=="offline")
            {
                var watch=controls.Keys.Select(id=>tasks.GetValueOrDefault(id))
                    .Where(t=>t!=null&&t.PeerId==peer&&t.Kind!="text"&&t.State is "waiting" or "transferring" or "paused")
                    .Select(t=>(Task:t!,Bytes:t!.Completed)).ToArray();
                if(watch.Length==0)return;
                await Task.Delay(TimeSpan.FromSeconds(15),token);
                if(service.Presence(peer)!="offline")return;
                foreach(var (task,bytes) in watch)
                {
                    if(!controls.TryGetValue(task.Id,out var control))continue;
                    lock(taskGate)
                    {
                        if(task.State is not ("transferring" or "waiting")||control.Control.IsPaused||task.Completed!=bytes)continue;
                        task.Message=OfflineReason;
                    }
                    try{control.Cancel.Cancel();}catch(ObjectDisposedException){}
                }
            }
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
    }
    private void Progress(UiTask task, TransferProgress p)
    {
        lock (taskGate)
        {
            task.Completed = p.Completed; task.Total = p.Total;
            bool paused = controls.TryGetValue(task.Id, out var c) && c.Control.IsPaused;
            task.State = paused && p.State == "transferring" ? "paused" : p.State; task.Speed = paused ? 0 : p.BytesPerSecond;
            if (p.FileId.Length > 0)
            {
                if (task.ProgressFile?.Id != p.FileId)
                {
                    string fileId = p.FileId;
                    task.ProgressFile = task.Files.Find(f => f.Id == fileId);
                }
                if (task.ProgressFile is { } current) current.Completed = p.FileCompleted;
            }
            if (p.State == "completed") foreach (var file in task.Files) file.Completed = file.Size;
        }
    }
    private async Task SendAsync(UiTask item, NearbyDevice target, IReadOnlyList<PickedFile> files)
    {
        var control = new TransferControl(); using var cancel = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        CancelSpeedForTransfer();
        controls[item.Id] = (control, cancel); bool entered = false;
        string stage = "connect";
        try
        {
            await sendSlots.WaitAsync(cancel.Token); entered = true;
            lock (taskGate) item.State = "connecting";
            var connected=await ConnectForDeliveryAsync(item,target,cancel.Token);
            await using (connected.Channel)
            {
                lock (taskGate) item.State = "waiting";
                await Transfers.SendAsync(connected.Channel, me, files.Select(f => f.Source).ToArray(), item.Id, new(settings.ChunkBytes, settings.LimitMiB), control, p => Progress(item, p), cancel.Token, offer => SetManifest(item, offer, files), value => stage = value);
            }
            if (settings.Notifications) notice = L.T("已完成发送：") + item.Name;
        }
        catch (Exception ex)
        {
            SetTransferFailure(item, ex, cancel.IsCancellationRequested);
            if (!cancel.IsCancellationRequested) RecordTransferFailure("send", stage, ex, item);
            if (settings.Notifications) notice = L.T("传输已结束：") + L.Error(item.Message);
        }
        finally { controls.TryRemove(item.Id, out var ignored); if(item.State!="failed")retrySources.TryRemove(item.Id,out _);foreach(var id in retrySources.Keys.Where(id=>!tasks.ContainsKey(id)).ToArray())retrySources.TryRemove(id,out _);foreach(var old in tasks.Values.Where(t=>t.State=="failed").OrderByDescending(t=>t.Created).Skip(100))retrySources.TryRemove(old.Id,out _);if (entered) sendSlots.Release(); await SaveHistoryAsync(); }
    }
    private async Task IncomingAsync(AuthenticatedConnection connection, CancellationToken ct)
    {
        if(connection.FirstMessage is {} speed&&speed.TryGetProperty("SpeedTest",out _)){await ServeSpeedTestAsync(connection,speed,ct);return;}
        if(connection.FirstMessage is {} chat&&chat.TryGetProperty("Chat",out _)){await ReceiveChatAsync(connection,chat,ct);return;}
        CancelSpeedForTransfer();
        // Pair-only sessions close immediately; transfer sessions begin with an encrypted manifest.
        UiTask? task = null; var control = new TransferControl(); using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string stage = "manifest";
        try
        {
            var authenticatedTrust=await trust.FindAsync(connection.Peer.Id)??throw new UnauthorizedAccessException();
            string folder = await Transfers.ReceiveAsync(connection.Channel, connection.Peer, Inbox, async offer =>
            {
                // Disk-space check is done before accepting any content.
                if (await trust.FindAsync(connection.Peer.Id) is not {} trusted||ConversationKey(trusted)!=ConversationKey(authenticatedTrust)) return false;
                if (!host.CanReceive) throw new IOException(L.T("接收目录的写入权限已失效"));
                var drive = new DriveInfo(host.Platform == "Windows" ? Path.GetPathRoot(Path.GetFullPath(Inbox))! : host.DataDirectory);
                if (host.Platform == "Windows" && !drive.IsReady) throw new IOException(L.T("接收磁盘不可用"));
                if (drive.IsReady && drive.AvailableFreeSpace < offer.Total + 64L * 1024 * 1024) throw new IOException(L.T("接收磁盘剩余空间不足"));
                if (settings.AutoAccept) return true;
                var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending[offer.Id] = (offer, answer);
                try { return await answer.Task.WaitAsync(TimeSpan.FromMinutes(2), cancel.Token); }
                finally { pending.TryRemove(offer.Id, out var ignored); }
            }, control, p => { if (task is not null) Progress(task, p); }, cancel.Token, offer =>
            {
                lock(taskGate)
                {
                    if(tasks.ContainsKey(offer.Id))throw new InvalidDataException(L.T("任务编号已存在，请新建发送任务"));
                    task = new() { Id = offer.Id, PeerId = connection.Peer.Id, Peer = connection.Peer.Name, Direction = "receive", Name = offer.Files.Length == 1 ? offer.Files[0].Name : L.F($"收到文件 · {offer.Files.Length} 个文件"), State = "waiting", Total = offer.Total, Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") };
                    task.ConversationKey=ConversationKey(authenticatedTrust);
                    SetManifest(task, offer); StoreTask(task); sessionTasks[task.Id] = 0; controls[task.Id] = (control, cancel);
                }
            },async (staging,token)=>
            {
                if(task is null)return;
                lock (taskGate) { task.State = "saving"; task.Speed = 0; }
                // Previews are generated while verified files remain in the private staging directory.
                if(settings.Thumbnails)
                {
                    var media = task.Files.Where(file => file.Mime.StartsWith("image/", StringComparison.Ordinal) ||
                        file.Mime.StartsWith("video/", StringComparison.Ordinal));
                    await Parallel.ForEachAsync(media, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token }, async (file, _) =>
                    {
                        // The transfer layer created this exact file after validating its name and digest.
                        string path = Path.Combine(staging, file.Id[..8] + "-" + file.Name);
                        try { file.Preview = await host.ThumbnailAsync(path, file.Mime); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        { System.Diagnostics.Debug.WriteLine("Optional transfer thumbnail unavailable: " + ex.GetType().Name); }
                    });
                }
                task.Folder=await host.PublishReceivedAsync(staging,token);
            },connection.FirstMessage,value => stage = value);
            if (task is not null)
            {
                task.Folder ??= folder;
                if(host.Platform=="Android"&&task.Folder!=folder&&Directory.Exists(folder))Directory.Delete(folder,true);
                task.Message=L.T("已保存至 ")+host.ReceiveLocation;
                if (settings.Notifications) notice = L.T("已接收并校验：") + task.Name;
            }
        }
        catch (Exception ex)
        {
            if (task is not null) SetTransferFailure(task, ex, cancel.IsCancellationRequested);
            if (!cancel.IsCancellationRequested) RecordTransferFailure("receive", stage, ex, task);
        }
        finally { if (task is not null){ controls.TryRemove(task.Id, out var ignored); await SaveHistoryAsync();} }
    }
    private void SetTransferFailure(UiTask task, Exception error, bool cancelled)
    {
        lock (taskGate)
        {
            bool offline = task.Message == OfflineReason;
            task.State = cancelled && !offline ? "cancelled" : "failed";
            if (!offline) task.Message = ConnectionRefused(error)?RefusedMessage:error is EndOfStreamException
                ? L.T("连接在传输完成前关闭，请查看接收端的失败详情或上传两端诊断日志")
                : error.Message;
            task.Speed = 0;
        }
    }
    private static bool IsFinished(string state) => state is "completed" or "failed" or "cancelled" or "rejected";
    public TransferNotificationSnapshot GetTransferNotificationSnapshot()
    {
        lock(taskGate)
        {
            var activeSession = new List<TransferNotificationTask>();
            foreach (var entry in sessionTasks)
            {
                if (tasks.TryGetValue(entry.Key, out var task) && task.Kind != "text")
                    activeSession.Add(new(task.Id, task.State, task.Direction, task.Total, task.Completed, task.Speed,
                        settings.NotificationDetails ? task.Name : null));
            }
            return new(settings.TransferNotifications, settings.XiaomiIsland, settings.Notifications, activeSession.ToArray());
        }
    }
    private static string ResolveLocalFile(UiTask task,UiFile file)
    {
        if(task.Direction=="send")return file.LocalPath??throw new IOException(L.T("旧记录没有源文件位置，请从文件管理器打开"));
        if(task.Folder is null||file.Id.Length!=32||!file.Id.All(Uri.IsHexDigit))throw new IOException(L.T("接收文件位置无效"));
        Transfers.ValidateName(file.Name);
        return Path.Combine(task.Folder,file.Id[..8]+"-"+file.Name);
    }
    private bool HasPrivateAndroidFiles()=>host.Platform=="Android"&&tasks.Values.Any(t=>t.Direction=="receive"&&t.Folder is not null&&!t.Folder.StartsWith("lantern-public:",StringComparison.Ordinal));
    private async Task SaveHistoryAsync(bool required=false)
    {
        await saveGate.WaitAsync();
        try
        {
            if (!settings.History||!historyLoaded) return;
            UiTask[] copy; lock (taskGate) copy = GetOrderedTasks().Where(t => IsFinished(t.State)||t.Kind=="text").ToArray();
            byte[] plain=JsonSerializer.SerializeToUtf8Bytes(copy,Json);
            try { await File.WriteAllBytesAsync(EncryptedHistoryPath + ".tmp",HistoryVault.Seal(plain,historyKey)); }
            finally { CryptographicOperations.ZeroMemory(plain); }
            File.Move(EncryptedHistoryPath + ".tmp", EncryptedHistoryPath, true);
            File.Delete(HistoryPath);File.Delete(HistoryPath+".tmp");
        }
        catch (Exception ex) when (!required && (ex is IOException or UnauthorizedAccessException)) { notice = L.T("文件传输状态已更新，但历史记录保存失败"); }
        finally { saveGate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        life.Cancel();CancelPairing(); foreach (var c in controls.Values)try{c.Cancel.Cancel();}catch(ObjectDisposedException){}
        if (service is not null) await service.DisposeAsync();
        await startupUpdateJob;await Task.WhenAll(outgoing.Values);serverUpdates.Dispose();if(pairingOperation is {} pairing)await pairing; await SaveHistoryAsync();CryptographicOperations.ZeroMemory(historyKey); life.Dispose();
    }
}
