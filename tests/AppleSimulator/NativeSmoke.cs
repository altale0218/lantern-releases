// Copied into the simulator build only. The Release project never includes this file.
using CoreGraphics;
using Foundation;
using UIKit;
using System.Security.Cryptography;
using System.Text;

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
            await DismissViewControllerAsync(true);
            await Task.Delay(500);
            var home=(HomePage)stacks[0].TopViewController!;
            Require(home.TableView.Window!=null&&home.TableView.VisibleCells.Any(c=>c is SendCard),"missing send card");
            await Capture("home");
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
                if(i==1)await Capture("progress");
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
            Phase("passed");
        }
        catch(Exception ex){Phase("FAILED "+ex.GetType().Name+" "+ex.Message);}
    }
}
