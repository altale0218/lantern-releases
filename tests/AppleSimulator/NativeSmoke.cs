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
            Require(home.TableView.VisibleCells.OfType<ActionBarCell>().Any(),"missing paired quick actions");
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
                var list=(NativeList)stacks[i].TopViewController!;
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
                    progress.FilterBy(2);
                    Require(progress.TableView.NumberOfSections()==2,"receive filter");
                    progress.FilterBy(0);progress.ExpandAll();
                    await Capture("expanded");
                    Require(progress.TableView.NumberOfRowsInSection(1)>2,"file details missing");
                    progress.ExpandAll();
                    State=original;
                    progress.Render();
                }
                if(i==2)
                {
                    await Capture("chats");
                    ((Conversations)list).Open("fictional-conversation");
                    await Capture("thread");
                    Require(stacks[i].TopViewController is ChatView,"chat did not open");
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
            center.Push(new ReleaseNotesPage(this,Lantern.AppLogic.AppRelease.Version,Lantern.AppLogic.AppRelease.Notes));
            await Capture("notes");
            Require(stacks[3].TopViewController is ReleaseNotesPage,"release notes unavailable");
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
            await Call(new{type="setting",key="theme",value="dark"});
            settings.TableView.SetContentOffset(new CGPoint(0,116),false);
            await Capture("dark");
            await Call(new{type="setting",key="theme",value="system"});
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
            Phase("passed");
        }
        catch(Exception ex){Phase("FAILED "+ex.GetType().Name+" "+ex.Message);}
    }
}
