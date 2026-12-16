// Copied into the simulator build only. The Release project never includes this file.
using CoreGraphics;
using Foundation;
using UIKit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lantern.iOS;

internal sealed partial class LanternTabs
{
    private bool observing;
    private readonly List<string> layoutFailures=[];
    private void Inspect(bool ok,string reason){if(!ok)layoutFailures.Add(reason);}
    private static string TestPath(string name)=>Path.Combine(Path.GetTempPath(),"native-"+name);
    private static void Phase(string value)=>File.AppendAllText(TestPath("phases"),value+Environment.NewLine);
    partial void OnResume(){if(ready)Phase("resumed");}
    partial void OnSuspend(){if(ready)Phase("suspended");}
    partial void ObserveNativePages()
    {
        if(observing)return;
        observing=true;
        _=ObserveAsync();
    }
    private static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }
    private static async Task Capture(string name)
    {
        await Task.Delay(800);
        Phase(name);
        for(int n=0;n<240;n++)
        {
            if(File.Exists(TestPath("captured-"+name)))return;
            await Task.Delay(250);
        }
        throw new InvalidOperationException("capture timeout "+name);
    }
    private sealed class TestSecrets : Lantern.Core.ISecretStore
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> values=new();
        public Task<string?> GetAsync(string key)=>Task.FromResult(values.GetValueOrDefault(key));
        public Task SetAsync(string key,string value){values[key]=value;return Task.CompletedTask;}
        public Task RemoveAsync(string key){values.TryRemove(key,out _);return Task.CompletedTask;}
    }
    private sealed class TestPeer(string platform):Lantern.AppLogic.IPlatformHost
    {
        public string DeviceName=>"示例设备";
        public string Platform=>platform;
        public string DataDirectory{get;}=TestPath("peer-"+Guid.NewGuid().ToString("N"));
        public bool UseUdpDiscovery=>false;
        public Lantern.Core.ISecretStore Secrets{get;}=new TestSecrets();
        public Task<IReadOnlyList<Lantern.AppLogic.PickedFile>> PickAsync()=>Task.FromResult<IReadOnlyList<Lantern.AppLogic.PickedFile>>([]);
        public Task OpenFolderAsync(string folder)=>Task.CompletedTask;
        public Task<string?> ThumbnailAsync(string file,string mime)=>Task.FromResult<string?>(null);
    }
    private async Task CheckPeer()
    {
        var host=new TestPeer(Host.Platform=="iOS"?"iPadOS":"iOS");
        suspended=true;
        try
        {
            await using var other=new Lantern.AppLogic.AppController(host);
            await other.InitializeAsync(0);
            var json=Lantern.AppLogic.AppController.Json;
            async Task<JsonElement> Command(Lantern.AppLogic.AppController target,object request)
            {
                var response=JsonSerializer.SerializeToElement(await target.DispatchAsync(JsonSerializer.SerializeToElement(request,json)),json);
                Require(response.B("ok"),"simulator command rejected "+request.GetType().Name);
                return response;
            }
            async Task<JsonElement> Read(Lantern.AppLogic.AppController target)=>JsonSerializer.SerializeToElement(await target.GetStateAsync(false),json);
            async Task<JsonElement> Find(Lantern.AppLogic.AppController target,string collection,Func<JsonElement,bool> match)
            {
                for(int i=0;i<150;i++)
                {
                    var found=(await Read(target)).Items(collection).FirstOrDefault(match);
                    if(found.ValueKind==JsonValueKind.Object)return found;
                    await Task.Delay(80);
                }
                throw new Exception("missing "+collection);
            }
            var code=(await Command(other,new{type="open-pairing"})).S("code");
            await Command(controller,new{type="pair",address="127.0.0.1",port=other.ListeningPort,code});
            var local=await Find(controller,"pairingRequests",_=>true);
            var remote=await Find(other,"pairingRequests",_=>true);
            Require(local.S("verificationCode")!=""&&local.S("verificationCode")==remote.S("verificationCode"),"verification mismatch");
            await Command(controller,new{type="pair-decision",id=local.S("id"),accept=true});
            await Command(other,new{type="pair-decision",id=remote.S("id"),accept=true});
            await Find(controller,"devices",p=>p.S("id")==other.LocalIdentity.Id&&p.B("online")&&p.B("trusted"));
            await Find(other,"devices",p=>p.S("id")==controller.LocalIdentity.Id&&p.B("online")&&p.B("trusted"));
            completedPair=(await Read(controller)).At("pairSuccess").S("id");
            Phase("authenticated");
            async Task Send(Lantern.AppLogic.AppController sender,Lantern.AppLogic.AppController receiver,string text)
            {
                var sent=await Command(sender,new{type="chat-send",peerId=receiver.LocalIdentity.Id,text});
                var outcome=await Find(sender,"tasks",t=>t.S("id")==sent.S("id")&&t.Done());
                Require(outcome.S("state")=="completed","message receipt failed "+outcome.S("message"));
                var copy=await Find(receiver,"tasks",t=>t.S("id")==sent.S("id")&&t.Done());
                Require(copy.S("chatText")==text&&copy.S("direction")=="receive","wrong message payload");
            }
            await Send(controller,other,"hi");
            await Send(controller,other,"hi");
            await Send(other,controller,"已收到，第二条也到了。");
            Phase("messages-verified");
            var payload=RandomNumberGenerator.GetBytes(100000);
            var selected=JsonSerializer.SerializeToElement(controller.SelectNativeFiles([new Lantern.AppLogic.PickedFile(
                new Lantern.Core.SourceFile("Sample.bin",payload.Length,"application/octet-stream",()=>Task.FromResult<Stream>(new MemoryStream(payload))),null)]),json);
            await Command(controller,new{type="send",peerId=other.LocalIdentity.Id,selectionId=selected.S("selectionId")});
            var transferred=await Find(other,"tasks",t=>t.S("name")=="Sample.bin"&&t.Done());
            Require(transferred.S("state")=="completed"&&File.ReadAllBytes(Directory.GetFiles(transferred.S("folder")).Single()).SequenceEqual(payload),"attachment mismatch");
            Phase("file-verified");
            await Command(controller,new{type="forget",id=other.LocalIdentity.Id});
        }
        finally{suspended=false;}
    }

    private async Task ObserveAsync()
    {
        try
        {
            var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(controller.LocalIdentity.Id)));
            if(File.Exists(TestPath("first")))
            {
                Require(File.ReadAllText(TestPath("first"))==id,"identity changed");
                Phase("restarted");
                return;
            }
            File.WriteAllText(TestPath("first"),id);
            await Task.Delay(1300);
            Require(PresentedViewController is UINavigationController {TopViewController:WelcomePage},"missing native welcome");
            var welcome=(WelcomePage)((UINavigationController)PresentedViewController!).TopViewController!;
            await Capture("guide");
            Require(Math.Abs(welcome.View!.SafeAreaLayoutGuide.LayoutFrame.Bottom-welcome.DoneButton.Frame.Bottom-12)<2,"guide action outside bottom safe area");
            await DismissViewControllerAsync(true);
            await Task.Delay(500);
            var home=(HomePage)stacks[0].TopViewController!;
            Require(home.TableView.Window!=null&&home.TableView.VisibleCells.Any(c=>c is SendCard),"missing send card");
            await Capture("home");
            var homeState=State;
            var devices=JsonNode.Parse(State.GetRawText())!;
            devices["devices"]=JsonNode.Parse("""
[{"id":"sample-one","name":"示例电脑","platform":"Windows","trusted":true,"online":true,"status":"online","connectionLabel":"在线 · 已验证","conversationKey":"sample-desktop"},{"id":"sample-two","name":"示例手机","platform":"Android","trusted":true,"online":false,"status":"checking","connectionLabel":"正在验证身份","conversationKey":"sample-phone"},{"id":"sample-three","name":"示例平板","platform":"iPadOS","trusted":true,"online":false,"status":"offline","connectionLabel":"离线","conversationKey":"sample-tablet"}]
""");
            State=JsonSerializer.SerializeToElement(devices);
            home.Render();
            await Capture("devices");
            var tile=home.TableView.VisibleCells.OfType<SendCard>().Single();
            var shortcuts=home.TableView.VisibleCells.Where(c=>c.AccessoryView is HomeActions).ToArray();
            Require(shortcuts.Length==3&&shortcuts.All(c=>c.AccessoryView!.Bounds.Width>=88&&c.AccessoryView.Bounds.Height>=44),"paired quick actions");
            Require(tile.Picker.Frame.Height>=44&&tile.Inbox.Frame.Height>=44&&!tile.Picker.Frame.IntersectsWith(tile.Inbox.Frame),"home file actions overlap");
            devices["settings"]!["fontScale"]=150;
            State=JsonSerializer.SerializeToElement(devices);
            home.Render();
            await Capture("largehome");
            devices["settings"]!["fontScale"]=100;
            var filesForSend=JsonSerializer.SerializeToElement(new{selection=new[]{
                new{name="行程安排.pdf",size=1270000},new{name="资料.zip",size=820000}}});
            var confirm=new SendConfirmation(this,filesForSend,"sample-desktop",null);
            Sheet(confirm);
            await Capture("send");
            var recipients=confirm.Targets.TableView;
            Inspect(recipients.NumberOfRowsInSection(0)==4&&recipients.CellAt(NSIndexPath.FromRowSection(0,0))?.AccessibilityIdentifier=="arrow.clockwise",
                "refresh must precede three trusted devices");
            Inspect(confirm.NavigationItem.RightBarButtonItem!.Enabled&&confirm.Files.Frame.Top>recipients.Frame.Bottom&&
                confirm.Files.Frame.Bottom<=confirm.View!.SafeAreaLayoutGuide.LayoutFrame.Bottom,"send file summary layout");
            confirm.Files.SendActionForControlEvents(UIControlEvent.TouchUpInside);
            await Capture("files");
            Require(confirm.NavigationController?.TopViewController is PendingFiles,"missing pending file list");
            confirm.NavigationController!.PopViewController(false);
            await Task.Delay(450);
            Inspect(confirm.NavigationItem.RightBarButtonItem!.Enabled,"lost selected device");
            await DismissViewControllerAsync(true);
            State=homeState;
            home.Render();
            home.TableView.SetContentOffset(new CGPoint(0,-home.TableView.AdjustedContentInset.Top-48),false);
            Require(home.TableView.BackgroundColor!.IsEqual(UIColor.SystemGroupedBackground),"different overscroll background");
            await Capture("pull");
            home.TableView.SetContentOffset(new CGPoint(0,-home.TableView.AdjustedContentInset.Top),false);
            PresentDeviceInfo();
            await Capture("info");
            Require(PresentedViewController is UINavigationController {TopViewController:DeviceInfoController info}
                &&info.TableView.NumberOfRowsInSection(0)==4 && info.NavigationItem.RightBarButtonItem!=null,"missing info sheet");
            await DismissViewControllerAsync(true);
            for(int i=0;i<4;i++)
            {
                Select(i);
                await Task.Delay(850);
                var root=stacks[i].TopViewController!;
                var list=root is ChatView pad?(NativeList)pad.Sidebar!:(NativeList)root;
                Require(list.TableView.Window!=null&&list.TableView.VisibleCells.Length>0,"missing native tab "+i);
                Require(list.TableView.MaximumZoomScale==1&&list.TableView.MinimumZoomScale==1,"unexpected tab zoom");
                if(i==1)
                {
                    var progress=(ProgressPage)list;
                    var original=State;
                    var fixture=JsonNode.Parse(State.GetRawText())!;
                    fixture["tasks"]=JsonNode.Parse("""
[
 {"id":"test-a","kind":"files","name":"设计提案与素材.zip","direction":"receive","peer":"示例电脑","created":"2026-09-05 13:12","state":"completed","total":10485760,"completed":10485760,"speed":0,"files":[{"name":"设计提案与素材.zip","size":10485760,"id":"one"}]},
 {"id":"test-b","kind":"files","name":"示例相册_秋季旅行_山林日落和远处的灯塔_原图_001.jpg","direction":"send","peer":"示例平板","created":"2026-09-05 13:14","state":"transferring","total":83886080,"completed":25165824,"speed":4194304,"files":[{"name":"示例相册_秋季旅行_山林日落和远处的灯塔_原图_001.jpg","size":83886080,"id":"two","completed":25165824}]},
 {"id":"test-c","kind":"files","name":"项目说明.docx","direction":"send","peer":"示例手机","created":"2026-09-05 13:11","state":"failed","message":"Unable to read beyond the end of the stream.","total":245760,"completed":0,"speed":0,"files":[{"name":"项目说明.docx","size":245760,"id":"doc"}]}
]
""");
                    State=JsonSerializer.SerializeToElement(fixture);
                    progress.Render();
                    await Capture("progress");
                    Require(progress.TableView.NumberOfSections()==4,"expected overview plus three sample tasks");
                    var live=progress.TableView.VisibleCells.OfType<TransferCell>().First();
                    fixture["tasks"]![1]!["completed"]=33554432;
                    State=JsonSerializer.SerializeToElement(fixture);
                    progress.Render();
                    Require(ReferenceEquals(live,progress.TableView.VisibleCells.OfType<TransferCell>().First()),"replaced live task during byte update");
                    var metric=progress.TableView.VisibleCells.OfType<ProgressOverviewCell>().Single();
                    progress.FilterBy(2);
                    await Task.Delay(350);
                    Require(ReferenceEquals(metric,progress.TableView.VisibleCells.OfType<ProgressOverviewCell>().Single()),"filter rebuilt segmented control");
                    Require(progress.TableView.NumberOfSections()==2,"receive filter");
                    progress.FilterBy(1);progress.FilterBy(0);
                    await Task.Delay(380);
                    progress.ExpandAll();
                    await Capture("expanded");
                    Require(progress.TableView.NumberOfRowsInSection(1)>2,"file details missing");
                    progress.ExpandAll();
                    await Task.Delay(360);
                    Require(progress.TableView.NumberOfRowsInSection(1)==2,"collapse left detail rows");
                    State=original;
                    progress.Render();
                }
                if(i==2)
                {
                    var retained=State;
                    var fixture=JsonNode.Parse(devices.ToJsonString())!;
                    var messages=JsonNode.Parse("""
[
 {"id":"demo-c","kind":"text","direction":"send","chatText":"hi","state":"failed","created":"2026-03-21 11:32:00","conversationKey":"sample-desktop","files":[]},
 {"id":"demo-b","kind":"files","direction":"send","name":"旅行手册.pdf","state":"completed","total":2150500,"created":"2026-03-21 11:31:00","conversationKey":"sample-desktop","files":[{"name":"旅行手册.pdf","mime":"application/pdf"}]},
 {"id":"demo-a","kind":"text","direction":"receive","chatText":"路线图整理好了吗？","state":"completed","created":"2026-03-21 11:30:00","conversationKey":"sample-desktop","files":[]}
]
""")!.AsArray();
                    fixture["tasks"]=messages;
                    State=JsonSerializer.SerializeToElement(fixture);
                    var contacts=(Conversations)list;
                    contacts.Render();
                    await Capture("chats");
                    var cell=contacts.TableView.VisibleCells.First();
                    var search=contacts.SearchBox;
                    var searchBounds=search.ConvertRectToView(search.Bounds,contacts.TableView);
                    var peer=cell.ConvertRectToView(cell.Bounds,contacts.TableView);
                    var padding=cell.BackgroundConfiguration!.BackgroundInsets;
                    Inspect(Math.Abs(searchBounds.Left-peer.Left-padding.Leading)<1&&Math.Abs(searchBounds.Right-peer.Right+padding.Trailing)<1,
                        $"search and peer edges differ {searchBounds} {peer}");
                    contacts.Open("sample-desktop");
                    await Task.Delay(950);
                    var chat=(ChatView)stacks[i].TopViewController!;
                    Require(stacks[i].ViewControllers!.Length==(Host.Platform=="iPadOS"?1:2),"duplicate conversation stack");
                    if(Host.Platform=="iPadOS")
                    {
                        Inspect(chat.Sidebar==contacts&&contacts.View!.Frame.Right<=chat.Log.View!.Frame.Left+1,"sidebar overlaps conversation");
                        contacts.Open("sample-phone");contacts.Open("sample-desktop");
                        Inspect(chat.Log.ActiveKey=="sample-desktop"&&stacks[i].ViewControllers!.Length==1,"switch created a second list");
                    }
                    Inspect(chat.Log.SendAnimations==0,"history animated as a new message");
                    messages.Insert(0,JsonNode.Parse("""{"id":"demo-d","kind":"text","direction":"send","chatText":"发过去了，记得看一下最后一页的集合地点。","created":"2026-03-21 11:33:00","state":"transferring","conversationKey":"sample-desktop","files":[]}"""));
                    State=JsonSerializer.SerializeToElement(fixture);
                    chat.Log.Render();
                    await Task.Delay(500);
                    Inspect(UIAccessibility.IsReduceMotionEnabled||chat.Log.SendAnimations==1,"outgoing animation missing");
                    messages[0]!["state"]="completed";
                    State=JsonSerializer.SerializeToElement(fixture);
                    chat.Log.Render();
                    await Capture("thread");
                    var bubbles=chat.Log.TableView.VisibleCells.OfType<ChatBubbleCell>().ToArray();
                    Inspect(bubbles.Length==4&&bubbles.All(b=>b.Bubble.Frame.Bottom<=b.Meta.Frame.Top&&
                        Math.Abs(b.Bubble.Frame.Right-b.Meta.Frame.Right)<1),"bubble status alignment");
                    Inspect(chat.Log.SendAnimations<=1,"receipt replayed animation");
                    var messageCell=bubbles.First(c=>chat.Log.MessageActions(c.Id!).Any(a=>a.Symbol=="doc.on.doc"));
                    var menuPath=chat.Log.TableView.IndexPathForCell(messageCell)!;
                    Require(chat.Log.GetContextMenuConfiguration(chat.Log.TableView,menuPath,CGPoint.Empty)!=null,"missing native bubble menu");
                    Require(chat.Log.MessageActions(messageCell.Id!).Any(a=>a.Danger&&a.Tap!=null),"missing confirmed deletion");
                    if(Host.Platform=="iPadOS")
                    {
                        // Resizing a child exercises both size classes even if
                        // Stage Manager declines a simulator rotation request.
                        var probe=new ChatView(this,"sample-desktop");
                        chat.AddChildViewController(probe);
                        var pane=probe.View!;
                        chat.View!.AddSubview(pane);
                        probe.DidMoveToParentViewController(chat);
                        foreach(int w in new[]{1366,720,719,390,320,1024})
                        {
                            pane.Frame=new CGRect(0,0,w,w>719?1024:600);
                            for(int pass=0;pass<3;pass++){pane.SetNeedsLayout();pane.LayoutIfNeeded();}
                            var side=probe.Sidebar!.View!;
                            var detail=probe.Log.View!;
                            Inspect(side.Hidden==(w<720)&&!detail.Hidden&&probe.Log.ActiveKey=="sample-desktop","wrong column count at "+w);
                            Inspect((side.Hidden?Math.Abs(detail.Frame.Left)<1:Math.Abs(side.Frame.Right-detail.Frame.Left)<1)
                                &&Math.Abs(detail.Frame.Right-w)<1,"column boundaries at "+w);
                            if(w==1366||w==390)
                            {
                                using var renderer=new UIGraphicsImageRenderer(pane.Bounds.Size);
                                using var png=renderer.CreatePng(ctx=>pane.Layer.RenderInContext(ctx.CGContext));
                                File.WriteAllBytes(TestPath(w==1366?"widechat.png":"narrowchat.png"),png.ToArray());
                            }
                            if(w==390)
                            {
                                probe.Open("");
                                pane.LayoutIfNeeded();
                                Inspect(!side.Hidden&&detail.Hidden,"narrow back navigation");
                                probe.Open("sample-desktop");
                            }
                            Phase("window-"+w);
                        }
                        probe.WillMoveToParentViewController(null);
                        pane.RemoveFromSuperview();
                        probe.RemoveFromParentViewController();
                        chat.Open("");
                    }
                    State=retained;
                    stacks[i].PopToRootViewController(false);
                }
            }
            var settings=(SettingsPage)stacks[3].TopViewController!;
            await Capture("settings");
            var savedScreen=State;
            var updateState=JsonNode.Parse(savedScreen.GetRawText())!;
            updateState["settings"]!["updateSource"]="gitee";
            updateState["ota"]=JsonNode.Parse("""{"phase":"current"}""");
            State=JsonSerializer.SerializeToElement(updateState);
            var center=new UpdatePage(this);
            stacks[3].PushViewController(center,true);
            await Task.Delay(650);
            Require(stacks[3].TopViewController==center&&PresentedViewController==null,"update center must be a pushed page");
            Require(center.TableView.VisibleCells.OfType<UpdateCardCell>().Count()==1,"expected one update status");
            await Capture("updates");
            center.Push(new SubscriptionPage(this));
            await Capture("subscription");
            stacks[3].PopViewController(false);
            center.Push(new ReleaseNotesPage(this,Lantern.AppLogic.AppRelease.Version,Lantern.AppLogic.AppRelease.Notes));
            await Capture("notes");
            Require(stacks[3].TopViewController is ReleaseNotesPage notes&&notes.TableView.NumberOfRowsInSection(0)==1,"release notes should be a single article");
            stacks[3].PopViewController(false);
            updateState["ota"]=JsonNode.Parse("""{"phase":"available","release":{"version":"9.0.0","size":18874368,"source":"altstore-cn","notes":"示例版本，便于检查新版预览与手动安装入口。"}}""");
            State=JsonSerializer.SerializeToElement(updateState);
            center.Render();
            await Capture("available");
            center.Push(new BackupUpdatePage(this));
            await Capture("backup");
            Require(stacks[3].TopViewController is BackupUpdatePage,"backup screen missing");
            stacks[3].PopViewController(false);
            updateState["settings"]!["updateSource"]="auto";
            updateState["ota"]=JsonNode.Parse("""{"phase":"choosing","sources":[{"id":"gitee","version":"9.0.0","attempts":3,"failures":0,"recommended":true,"milliseconds":55,"bytesPerSecond":5242880},{"id":"github","version":"9.0.0","attempts":3,"failures":0,"milliseconds":155,"bytesPerSecond":1048576}]}""");
            State=JsonSerializer.SerializeToElement(updateState);
            center.Render();
            await Capture("routes");
            State=savedScreen;
            stacks[3].PopViewController(false);
            await Task.Delay(500);
            Require(stacks[3].TopViewController==settings,"update back navigation lost settings");
            var choices=new OptionsPage(this,"字体大小","fontScale",[("90","90%"),("100","100%"),("110","110%"),("125","125%"),("150","150%")],true);
            stacks[3].PushViewController(choices,true);
            await Task.Delay(850);
            await Capture("options");
            var options=choices.TableView.VisibleCells;
            Require(options.Count(c=>c.Accessory==UITableViewCellAccessory.Checkmark)==1&&
                options.All(c=>c.Accessory!=UITableViewCellAccessory.DisclosureIndicator),"single-selection accessory");
            stacks[3].PopViewController(false);
            await Task.Delay(700);
            var toggle=settings.TableView.VisibleCells.Select(c=>c.AccessoryView).OfType<UISwitch>().First(t=>t.AccessibilityLabel=="自动接收");
            var previous=toggle.On;
            toggle.SetState(!previous,true);
            toggle.SendActionForControlEvents(UIControlEvent.ValueChanged);
            await Task.Delay(1000);
            Require(Settings.B("autoAccept")!=previous,"switch not persisted");
            async Task Theme(string value)
            {
                await Call(new{type="setting",key="theme",value});
                for(int n=0;n<20&&Settings.S("theme")!=value;n++)await Task.Delay(100);
                await Task.Delay(350);
                Require(Settings.S("theme")==value,"theme did not persist");
            }
            void CheckTheme(UIUserInterfaceStyle expected)
            {
                var traits=settings.TraitCollection;
                Inspect(traits.UserInterfaceStyle==expected&&settings.View!.Window!=null,"visible settings appearance "+expected);
                Inspect(View!.TraitCollection.UserInterfaceStyle==expected&&stacks[3].View!.TraitCollection.UserInterfaceStyle==expected,
                    "selected navigation hierarchy "+expected);
                // iPadOS 18+ uses SetTabs and the floating UITab presentation.
                if(OperatingSystem.IsIOSVersionAtLeast(18)&&Host.Platform=="iPadOS")
                    Inspect(SelectedTab?.Identifier=="tab3"&&stacks[3].View!.Window!=null&&
                        stacks[3].NavigationBar.TraitCollection.UserInterfaceStyle==expected,"iPad settings navigation "+expected);
                else Inspect(TabBar.Window!=null&&!TabBar.Hidden&&TabBar.TraitCollection.UserInterfaceStyle==expected,
                    "visible bottom tab bar "+expected);
                Phase("palette-"+expected+"-"+(TabBar.Window==null?"detached":TabBar.Hidden?"hidden":"visible"));
                Inspect(Accent.GetResolvedColor(traits).IsEqual(Color(Settings.S("accent"),expected==UIUserInterfaceStyle.Dark)),"theme accent "+expected);
            }
            await Theme("light");
            int animations=ThemeTransitions;
            await Theme("dark");
            await Capture("dark");
            CheckTheme(UIUserInterfaceStyle.Dark);
            await Theme("light");
            await Capture("light");
            CheckTheme(UIUserInterfaceStyle.Light);
            if(!UIAccessibility.IsReduceMotionEnabled&&!UIAccessibility.IsReduceTransparencyEnabled&&UIView.AnimationsEnabled)
                Inspect(ThemeTransitions>=animations+2,"expected native theme transitions");
            await Theme("system");
            await Capture("systemdark");
            CheckTheme(UIUserInterfaceStyle.Dark);
            await Capture("systemlight");
            CheckTheme(UIUserInterfaceStyle.Light);
            Phase("themes-verified");
            await Call(new{type="setting",key="autoAccept",value=previous});
            Select(0);
            await Task.Delay(1500);
            Require(home.TableView.Window!=null && PresentedViewController==null,"home still transitioning");
            Sheet(new PairPage(this,default));
            for(int i=0;i<60&&State.At("pairCode").S("code").Length!=8;i++)await Task.Delay(200);
            await Task.Delay(900);
            Require(PresentedViewController is UINavigationController { TopViewController:PairPage },"pairing sheet unavailable");
            Require(State.At("pairCode").S("code").Length==8,"missing pairing code");
            var pairing=(PairPage)((UINavigationController)PresentedViewController!).TopViewController!;
            var digits=pairing.TableView.VisibleCells.OfType<PairCodeCell>().Single().Digits;
            Require(digits.Length==8 && digits.All(x=>x.TextAlignment==UITextAlignment.Center && x.Bounds.Width>0 &&
                Math.Abs(x.Bounds.Width-digits[0].Bounds.Width)<1 && x.TextColor!.IsEqual(Accent)), "digit geometry or theme");
            Require(digits[4].Frame.Left-digits[3].Frame.Right>digits[1].Frame.Left-digits[0].Frame.Right,"missing group gap");
            await DismissViewControllerAsync(true);
            for(int i=0;i<40&&State.At("pairCode").S("code")!="";i++)await Task.Delay(200);
            Require(State.At("pairCode").S("code")=="","pair code still active after dismissal");
            var known=new PairPage(this,JsonSerializer.SerializeToElement(new{name="示例手机 Pro",platform="Android",address="192.0.2.1",port=53319}));
            Sheet(known);
            await Task.Delay(1050);
            var pinCell=known.TableView.VisibleCells.OfType<PairEntryCell>().Single();
            Inspect(known.TableView.NumberOfSections()==1&&!pinCell.Connect.Enabled&&pinCell.Digits.Length==8,"empty pairing request");
            pinCell.Code.Text="0123";pinCell.Code.SendActionForControlEvents(UIControlEvent.EditingChanged);
            await Capture("pin");
            Inspect(!pinCell.Connect.Enabled&&pinCell.Digits[0].Text=="0"&&pinCell.Digits[4].Text=="","partial pairing code");
            pinCell.Code.Text="01234567";pinCell.Code.SendActionForControlEvents(UIControlEvent.EditingChanged);
            known.Render();
            await Capture("filled");
            Inspect(pinCell.Connect.Enabled&&pinCell.Digits.All(x=>x.Bounds.Width>0&&Math.Abs(x.Bounds.Width-pinCell.Digits[0].Bounds.Width)<1)
                &&pinCell.Digits[7].Text=="7"&&pinCell.Code.Text=="01234567","eight digit input after state refresh");
            pinCell.Code.Text="0123456";pinCell.Code.SendActionForControlEvents(UIControlEvent.EditingChanged);
            Inspect(!pinCell.Connect.Enabled&&pinCell.Digits[7].Text=="","backspace pairing digits");
            pinCell.Code.ResignFirstResponder();
            await DismissViewControllerAsync(true);
            await Task.Delay(500);
            // A fictional completion without a local code exercises the initiator's path.
            var priorState=State;
            var completion=JsonNode.Parse(priorState.GetRawText())!;
            completion["pairSuccess"]=JsonNode.Parse("""{"id":"example-complete","name":"示例平板","platform":"iPadOS"}""");
            State=JsonSerializer.SerializeToElement(completion);
            Prompts();
            await Task.Delay(850);
            Require(PresentedViewController is UINavigationController {TopViewController:PairSuccessPage},"missing independent completion sheet");
            await Capture("success");
            State=priorState;
            await DismissViewControllerAsync(true);
            var example=Path.Combine(Host.TransferInbox,"Transfer-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(example);
            File.WriteAllText(Path.Combine(example,"01234567-旅行清单.txt"),"模拟器示例");
            var saved=await Host.PublishReceivedAsync(example,CancellationToken.None);
            Require(!Directory.Exists(example)&&Directory.Exists(saved),"expected a move without duplication");
            var entry=Host.ReadSavedItems().Single(x=>x.Title=="旅行清单.txt");
            Require(File.ReadAllText(entry.Path)=="模拟器示例"&&entry.Path.Contains("/Documents/Received/"),"saved contents or location");
            Host.ValidateSavedItem(entry);
            var inbox=new ReceivedPage(this);
            stacks[0].PushViewController(inbox,true);
            await Task.Delay(900);
            await inbox.Reload();
            await Capture("inbox");
            Require(inbox.TableView.VisibleCells.Any(c=>c.AccessoryView is UIButton),"file without a task missing management menu");
            await Host.DeleteLocalFileAsync(entry.Path);
            Require(!Host.ReadSavedItems().Any(x=>x.Path==entry.Path),"saved file deletion failed");
            stacks[0].PopViewController(false);
            await CheckPeer();
            foreach(string code in new[]{"en","ja","ko","zh-Hant","zh-Hans"})
            {
                await Call(new{type="setting",key="language",value=code});
                for(int i=0;i<30&&Settings.S("language")!=code;i++)await Task.Delay(100);
                await Task.Delay(350);
                Require(Settings.S("language")==code&&Lantern.Core.UiText.Code==code,"Locale switch "+code);
                var titles=new[]{"传输","进度","聊天","设置"};
                for(int index=0;index<titles.Length;index++)
                {
                    var actual=OperatingSystem.IsIOSVersionAtLeast(18)&&Host.Platform=="iPadOS"
                        ? GetTab("tab"+index)?.Title : stacks[index].TabBarItem.Title;
                    Require(actual==Lantern.Core.UiText.T(titles[index]),$"Tab {index} locale {code}: {actual}");
                }
                Require(stacks[3].TopViewController is SettingsPage page&&page.View!.Window!=null&&page.Title==Lantern.Core.UiText.T("设置"),"Visible settings locale "+code);
                if(code=="en"||code=="ja")await Capture("locale-"+code);
            }
            Require(layoutFailures.Count==0,string.Join(" / ",layoutFailures));
            Phase("passed");
        }
        catch(Exception ex){Phase("FAILED "+ex.GetType().Name+" "+ex.Message);}
    }
}
