using System.Net;
using Foundation;
using Lantern.AppLogic;
using Lantern.Core;

namespace Lantern.iOS;

// Bonjour records only locate a candidate. The shared handshake authenticates every operation.
internal sealed class BonjourDiscovery(AppController controller) : IDisposable
{
    private const string Type = LocalServiceIdentity.Type + ".";
    private readonly Dictionary<string, NSNetService> services = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NearbyDevice> resolved = new(StringComparer.OrdinalIgnoreCase);
    private NSNetServiceBrowser? browser;
    private NSNetService? advertised;
    private long retryAt, nextObservation;
    private long nextScan;
    private int seenRefresh;

    public void Refresh(bool restart = false)
    {
        if (!controller.IsDiscoverable) { Stop(); return; }
        long now = Environment.TickCount64;
        if (restart || retryAt != 0 && now >= retryAt) Stop();
        if(seenRefresh!=controller.DiscoveryRefresh&&now>=nextScan)
        {
            seenRefresh=controller.DiscoveryRefresh;nextScan=now+1800;
            var old=browser;
            browser=null;
            old?.Stop();old?.Dispose();
            foreach(string key in services.Keys.ToArray())Remove(key);
        }
        if (browser is null)
        {
            if(advertised==null)
            {
                advertised = new NSNetService(LocalServiceIdentity.Domain, Type, LocalServiceIdentity.InstanceName(controller.LocalIdentity), controller.ListeningPort);
                advertised.PublishFailure += (sender, _) => { if (sender == advertised) Retry(); };
                using var txt = NSData.FromArray(LocalServiceIdentity.ModelRecord(controller.DiscoveryModel));
                advertised.SetTxtRecordData(txt);
                advertised.Publish(NSNetServiceOptions.NoAutoRename);
            }
            browser = new NSNetServiceBrowser();
            browser.FoundService += (sender, found) => { if (sender == browser) Resolve(found.Service); };
            browser.ServiceRemoved += (sender, removed) => { if (sender == browser) Remove(removed.Service.Name); };
            browser.NotSearched += (sender, _) => { if (sender == browser) Retry(); };
            browser.SearchForServices(Type, LocalServiceIdentity.Domain);
        }
        if (now < nextObservation) return;
        nextObservation = now + 2_000;
        foreach (var route in resolved.Values) controller.ObserveLocalService(route.Identity, route.Address, route.Port);
    }

    private void Retry() => retryAt = Environment.TickCount64 + 12_000;

    private void Resolve(NSNetService service)
    {
        string name = service.Name;
        if (services.Count >= 100 || services.ContainsKey(name)) return;
        if (LocalServiceIdentity.Parse(name) is not { } identity || identity.Id == controller.LocalIdentity.Id) return;
        services.Add(name, service);
        // Address and TXT delivery can occur in either order. Keep the most recent valid
        // model only for this discovery instance, never as a credential.
        string? model=null;
        bool Current()=>services.TryGetValue(name,out var observed)&&ReferenceEquals(observed,service);
        service.UpdatedTxtRecordData+=(_,update)=>
        {
            if(!Current()||update.Data is null||LocalServiceIdentity.ReadModel(update.Data.ToArray()) is not {} label)return;
            model=label;
            if(!resolved.TryGetValue(name,out var route))return;
            var candidate=LocalServiceIdentity.WithModel(identity,label);
            resolved[name]=route with{Identity=candidate};
            controller.ObserveLocalService(candidate,route.Address,route.Port);
        };
        service.AddressResolved += (_, _) =>
        {
            if(!Current())return;
            foreach (var endpoint in service.Addresses ?? [])
            {
                byte[] bytes = endpoint.ToArray();
                // Darwin sockaddr_in: length, AF_INET, network-order port, four IPv4 bytes.
                if (bytes.Length < 16 || bytes[1] != 2) continue;
                var ip = new IPAddress(bytes.AsSpan(4, 4));
                if (!LocalServiceIdentity.IsEndpoint(ip, (int)service.Port)) continue;
                using var txt = service.GetTxtRecordData();
                if(txt!=null)model??=LocalServiceIdentity.ReadModel(txt.ToArray());
                var candidate = LocalServiceIdentity.WithModel(identity, model);
                resolved[name] = new(candidate, ip.ToString(), (int)service.Port, DateTimeOffset.UtcNow);
                controller.ObserveLocalService(candidate, ip.ToString(), (int)service.Port);
                break;
            }
        };
        service.ResolveFailure += (_, _) =>
        {
            if (!services.TryGetValue(name, out var current) || current != service) return;
            Remove(name);
            Retry();
        };
        service.StartMonitoring();
        service.Resolve(5);
    }

    private void Remove(string name)
    {
        resolved.Remove(name);
        if (services.Remove(name, out var service))
        {
            service.StopMonitoring();
            service.Stop();
        }
    }

    public void Stop()
    {
        retryAt = nextObservation = 0;
        browser?.Stop();
        browser?.Dispose();
        browser = null;
        advertised?.Stop();
        advertised?.Dispose();
        advertised = null;
        foreach (string key in services.Keys.ToArray()) Remove(key);
    }

    public void Dispose() => Stop();
}
