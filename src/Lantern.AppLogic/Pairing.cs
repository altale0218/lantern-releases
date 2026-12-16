using L = Lantern.Core.UiText;
using System.Collections.Concurrent;
using System.Text.Json;
using Lantern.Core;

namespace Lantern.AppLogic;

public sealed partial class AppController
{
    private sealed record PendingPair(string Id,PairingChallenge Challenge,DateTimeOffset Expires,TaskCompletionSource<bool> Answer);
    private readonly ConcurrentDictionary<string,PendingPair> pairingRequests=new();
    private readonly object pairingGate=new();
    private CancellationTokenSource? pairingCancel;
    private Task? pairingOperation;
    private sealed record PairSuccess(string Id,string Name,string Platform);
    private volatile PairSuccess? pairSuccess;
    private string? invitation;
    private DateTimeOffset inviteUntil,nextInvite;
    private void OnPaired(DeviceIdentity peer)
    {
        lock(pairingGate)
        {
            invitation=null;pairCode=null;
            pairSuccess=new(Guid.NewGuid().ToString("N"),peer.Name,peer.Platform);
            currentNotice=new(L.T("双方已确认配对，设备密钥已安全保存"),"paired");
        }
    }
    private bool PairBusy=>pairingOperation is {IsCompleted:false}||!pairingRequests.IsEmpty;
    private void RequestCodeDisplay()
    {
        lock(pairingGate)
        {
            var now=DateTimeOffset.UtcNow;
            if(now<nextInvite||PairBusy||pairCode is {} p&&p.Expires>now||!IsDiscoverable)return;
            invitation=Guid.NewGuid().ToString("N");
            inviteUntil=now.AddSeconds(20);
            nextInvite=now.AddMinutes(2);
        }
    }
    private (string? Invite,object? Code,PairSuccess? Success) PairSnapshot()
    {
        lock(pairingGate)
        {
            var now=DateTimeOffset.UtcNow;
            return (IsDiscoverable&&!PairBusy&&now<inviteUntil?invitation:null,
                pairCode is {} p&&p.Expires>now?new{code=p.Code,expires=p.Expires}:null,pairSuccess);
        }
    }
    private object OpenCode(string? token)
    {
        lock(pairingGate)
        {
            if(PairBusy||token!=null&&(!IsDiscoverable||token!=invitation||DateTimeOffset.UtcNow>=inviteUntil))
                throw new IOException(L.T("邀请已失效或正在配对，请稍后再试"));
            invitation=null;
            var p=service.Pairing.Open();
            pairCode=p;
            return new{ok=true,code=p.Code,expires=p.Expires};
        }
    }

    private async Task<bool> ConfirmPairingAsync(PairingChallenge challenge,CancellationToken ct)
    {
        var request=new PendingPair(Guid.NewGuid().ToString("N"),challenge,DateTimeOffset.UtcNow.AddSeconds(90),new(TaskCreationOptions.RunContinuationsAsynchronously));
        lock(pairingGate)
        {
            if(!pairingRequests.IsEmpty)return false;
            pairingRequests[request.Id]=request;
        }
        // Keep the accepted request visible while the other device is deciding.
        // The core approval token is cancelled when both decisions finish or fail.
        ct.Register(()=>pairingRequests.TryRemove(request.Id,out _));
        try{return await request.Answer.Task.WaitAsync(TimeSpan.FromSeconds(90),ct);}
        catch{pairingRequests.TryRemove(request.Id,out _);throw;}
    }
    private object BeginPairing(string address,string code,int port,string? expectedId)
    {
        LocalNetwork.Parse(address);
        if(expectedId is {Length:>0}&&(!Guid.TryParseExact(expectedId,"N",out var target)||target==Guid.Empty||expectedId==me.Id))
            throw new IOException(L.T("所选设备已失效，请刷新后重试"));
        if(code.Length!=8||!code.All(char.IsAsciiDigit)||port is <1024 or >65535)throw new IOException(L.T("请输入有效的局域网地址和 8 位匹配码"));
        lock(pairingGate)
        {
            if(pairingOperation is {IsCompleted:false}||!pairingRequests.IsEmpty)throw new IOException(L.T("已有配对请求，请先完成或取消"));
            invitation=null;
            service.Pairing.Close();pairCode=null;
            pairingCancel=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            var cancel=pairingCancel;
            pairingOperation=Task.Run(async()=>
            {
                try
                {
                    var connection=await service.ConnectAsync(address,port,code,expectedId,cancel.Token);
                    await using(connection.Channel)await connection.Channel.SendJsonAsync(new{PairOnly=true},cancel.Token);
                    currentNotice=new(L.T("双方已确认配对，设备密钥已安全保存"),"paired");
                }
                catch(OperationCanceledException){if(!life.IsCancellationRequested)currentNotice=new(L.T("配对已取消或超时，未建立新的信任"),"pair-canceled");}
                catch(Exception ex) when(ex is not OutOfMemoryException)
                {if(!life.IsCancellationRequested)currentNotice=ex is UnauthorizedAccessException
                    ?new(L.T("配对被拒绝或对方版本不支持双方确认，请检查两端版本"),"pair-declined")
                    :new(L.T("配对未完成，请检查匹配码、两端版本与局域网连接后重试"),"pair-failed");}
                finally{lock(pairingGate){if(pairingCancel==cancel)pairingCancel=null;}cancel.Dispose();}
            });
        }
        return new{ok=true,started=true,message=L.T("正在验证匹配码，随后请在两端确认设备")};
    }
    private object AnswerPairing(string id,bool accept)
    {
        if(!pairingRequests.TryGetValue(id,out var request)||DateTimeOffset.UtcNow>=request.Expires)throw new IOException(L.T("配对请求已过期"));
        if(!request.Answer.TrySetResult(accept))throw new IOException(L.T("此请求已经处理"));
        return new{ok=true,message=accept?L.T("已确认，等待对方确认"):L.T("已拒绝配对")};
    }
    private void CancelPairing()
    {
        lock(pairingGate)
        {
            invitation=null;pairCode=null;
            try{pairingCancel?.Cancel();}catch(ObjectDisposedException){}
            foreach(var request in pairingRequests.Values)
            {
                request.Answer.TrySetResult(false);
                try{request.Challenge.Cancel?.Invoke();}catch(ObjectDisposedException){}
            }
        }
        service?.Pairing.Close();
    }
}
