using L = Lantern.Core.UiText;
using CoreGraphics;
using Foundation;
using Lantern.AppLogic;
using System.Text.Json;
using UIKit;

namespace Lantern.iOS;

internal sealed record Row(string Symbol,string Title,string Detail="",Action? Tap=null,
    bool Selected=false,bool Danger=false,bool Hero=false,string? Toggle=null,double? Progress=null,
    string? Thumbnail=null,string? ThumbnailTask=null,string? FileId=null,bool? Sent=null,UIColor? Color=null,ProgressSummary? Summary=null,ProgressItem? Transfer=null,
    UpdateDisplay? Update=null,bool Direct=false,bool Highlighted=false,bool Failed=false,string? HomePeer=null);
internal sealed record Group(string Header,Row[] Rows,string Footer="");

internal abstract class NativeList : UITableViewController
{
    protected readonly LanternTabs App;
    protected JsonElement State=>App.State;
    protected JsonElement Settings=>App.Settings;
    private Group[] groups=[];
    protected Row RowAt(NSIndexPath path)=>groups[path.Section].Rows[path.Row];
    private readonly Dictionary<string,UISwitch> switches=new();
    private readonly HashSet<string> changing=[];
    private string appearance="";
    private bool lastUpdate;
    protected virtual bool UpdateButton=>false;
    protected virtual bool Refreshable=>false;
    protected virtual bool ShowClose=>false;
    protected virtual bool ShowDisclosure=>true;
    internal NativeList(LanternTabs app,string title,UITableViewStyle style=UITableViewStyle.InsetGrouped):base(style)
    {
        App=app;Title=title;App.Track(this);
    }
    protected abstract IEnumerable<Group> Build();
    protected virtual void ConfigureRow(Row row,UIListContentConfiguration content,UIBackgroundConfiguration background){}
    protected virtual bool UpdateVisible(UITableViewCell? cell,Row previous,Row current)=>false;
    protected static UIBarButtonItem Button(string symbol,string label,Action action) =>
        new(UIImage.GetSystemImage(symbol)!,UIBarButtonItemStyle.Plain,(_,_)=>action()){AccessibilityLabel=label};
    protected virtual void Buttons()
    {
        if(ShowClose)NavigationItem.LeftBarButtonItem=new UIBarButtonItem(UIBarButtonSystemItem.Close,(_,_)=>Close()){AccessibilityLabel=L.T("关闭")};
        if(UpdateButton)NavigationItem.RightBarButtonItem=Updates();
    }
    protected UIBarButtonItem Updates()=>Button(lastUpdate?"arrow.down.circle.fill":"arrow.down.circle",lastUpdate?L.T("发现新版本"):L.T("更新中心"),()=>Push(new UpdatePage(App)));
    protected virtual void Close()=>DismissViewController(true,null);
    internal void Push(UIViewController page)
    {
        if(NavigationController!=null&&(NavigationController.TopViewController==this || (ParentViewController!=null && NavigationController.TopViewController==ParentViewController)))
            NavigationController!.PushViewController(page,true);
    }
    protected void Confirm(string title,string body,string action,Action accepted) =>
        App.Message(title,body,accepted,action,true);
    protected async void RefreshPeers()
    {
        await App.Call(new {type="refresh-devices"});
        RefreshControl?.EndRefreshing();
    }
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        NavigationItem.LargeTitleDisplayMode=UINavigationItemLargeTitleDisplayMode.Never;
        NavigationItem.BackButtonDisplayMode=UINavigationItemBackButtonDisplayMode.Minimal;
        TableView.BackgroundColor=UIColor.SystemGroupedBackground;
        TableView.RowHeight=UITableView.AutomaticDimension;
        TableView.EstimatedRowHeight=70;
        TableView.KeyboardDismissMode=UIScrollViewKeyboardDismissMode.Interactive;
        if(OperatingSystem.IsIOSVersionAtLeast(26))
        {
            TableView.TopEdgeEffect.Style=UIScrollEdgeEffectStyle.SoftStyle;
            TableView.BottomEdgeEffect.Style=UIScrollEdgeEffectStyle.SoftStyle;
        }
        if(Refreshable)
        {
            RefreshControl=new UIRefreshControl();
            RefreshControl.ValueChanged+=(_,_)=>RefreshPeers();
        }
        Buttons();
    }
    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);Render();
    }
    protected virtual bool Transition(Group[] old,Group[] next)=>false;
    internal virtual void Render()
    {
        if(!IsViewLoaded)return;
        if(State.ValueKind!=JsonValueKind.Object)
        {
            if(TableView.BackgroundView==null)
            {
                var wheel=new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium);
                wheel.StartAnimating();TableView.BackgroundView=wheel;
            }
            return;
        }
        TableView.BackgroundView=null;
        bool update=State.At("ota").S("phase")=="available";
        if(lastUpdate!=update){lastUpdate=update;Buttons();}
        string style=$"{Settings.S("accent")}/{App.Scale}/{App.FontScale}/{TraitCollection.PreferredContentSizeCategory}/{TraitCollection.UserInterfaceStyle}";
        foreach(var (key,toggle) in switches)
            if(!toggle.Tracking&&!changing.Contains(key)&&toggle.On!=Settings.B(key))toggle.SetState(Settings.B(key),true);
        var old=groups;
        var next=Build().Where(g=>g.Rows.Length!=0).ToArray();
        bool structure=style!=appearance||old.Length!=next.Length||old.Where((g,i)=>g.Header!=next[i].Header||
            g.Footer!=next[i].Footer||g.Rows.Length!=next[i].Rows.Length).Any();
        bool sameAppearance=appearance==style;
        appearance=style;
        groups=next;
        if(sameAppearance&&Transition(old,next))return;
        if(structure)
        {
            TableView.ReloadData();
            return;
        }
        var paths=new List<NSIndexPath>();
        foreach(var index in TableView.IndexPathsForVisibleRows??[])
        {
            int i=index.Section,j=index.Row;
            var a=old[i].Rows[j];var b=next[i].Rows[j];
            if(a.Summary!=null&&b.Summary!=null&&UpdateVisible(TableView.CellAt(index),a,b))continue;
            if(b.Sent!=null&&UpdateVisible(TableView.CellAt(index),a,b))continue;
            if(a.Transfer is {} current&&b.Transfer is {State:"transferring"} tick&&
                current with{Amount=tick.Amount,Ratio=tick.Ratio,Note=tick.Note}==tick&&
                (a with{Tap=null,Transfer=tick})==(b with{Tap=null})&&TableView.CellAt(index) is TransferCell cell)
            {
                if(current!=tick)cell.UpdateMeter(tick,true);
                continue;
            }
            if((a with{Tap=null})!=(b with{Tap=null}))paths.Add(index);
        }
        if(paths.Count!=0)UIView.PerformWithoutAnimation(()=>TableView.ReloadRows(paths.ToArray(),UITableViewRowAnimation.None));
    }
    public override nint NumberOfSections(UITableView tableView)=>groups.Length;
    public override nint RowsInSection(UITableView tableView,nint section)=>groups[(int)section].Rows.Length;
    public override string? TitleForHeader(UITableView tableView,nint section)=>groups[(int)section].Header is {Length:>0} s?s:null;
    public override string? TitleForFooter(UITableView tableView,nint section)=>groups[(int)section].Footer is {Length:>0} s?s:null;
    public override void RowSelected(UITableView tableView,NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath,true);
        groups[indexPath.Section].Rows[indexPath.Row].Tap?.Invoke();
    }
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath indexPath)
    {
        Row row=groups[indexPath.Section].Rows[indexPath.Row];
        var cell=tableView.DequeueReusableCell("row")??new UITableViewCell(UITableViewCellStyle.Subtitle,"row");
        cell.AccessoryView=null;
        cell.Accessory=row.Selected?UITableViewCellAccessory.Checkmark:ShowDisclosure&&!row.Direct&&row.Tap!=null&&!row.Hero&&!row.Danger&&row.Sent==null
            ? UITableViewCellAccessory.DisclosureIndicator : UITableViewCellAccessory.None;
        cell.SelectionStyle=row.Tap==null?UITableViewCellSelectionStyle.None:UITableViewCellSelectionStyle.Default;
        var config=cell.DefaultContentConfiguration;
        var accent=row.Danger?UIColor.SystemRed:row.Color??App.Accent;
        bool outgoing=row.Sent==true;
        var padding=(row.Hero?21:row.Sent!=null?10:13)*App.Scale;
        config.DirectionalLayoutMargins=new NSDirectionalEdgeInsets(padding,16,padding,16);
        config.Text=row.Title;
        config.TextProperties.NumberOfLines=0;
        config.TextProperties.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize((row.Hero?21:16)*App.FontScale,
            row.Hero?UIFontWeight.Bold:row.Sent!=null?UIFontWeight.Regular:UIFontWeight.Medium));
        config.TextProperties.Color=row.Danger?UIColor.SystemRed:row.Hero?App.Accent:row.Color??UIColor.Label;
        config.SecondaryText=row.Detail==""?null:row.Detail;
        config.SecondaryTextProperties.NumberOfLines=0;
        config.SecondaryTextProperties.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize((row.Sent!=null?12:14)*App.FontScale));
        config.SecondaryTextProperties.Color=UIColor.SecondaryLabel;
        config.TextToSecondaryTextVerticalPadding=5;
        if(row.Symbol=="release-body")
        {
            var style=new NSMutableParagraphStyle{LineSpacing=5,LineBreakMode=UILineBreakMode.WordWrap};
            config.TextProperties.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(16*App.FontScale));
            config.AttributedText=new NSAttributedString(row.Title,new UIStringAttributes{ParagraphStyle=style});
            config.DirectionalLayoutMargins=new NSDirectionalEdgeInsets(17,18,17,18);
        }
        else if(row.Symbol!="")
        {
            using var spec=UIImageSymbolConfiguration.Create((row.Hero?31:20)*App.Scale,UIImageSymbolWeight.Medium);
            config.Image=UIImage.GetSystemImage(row.Symbol,spec);
            config.ImageProperties.TintColor=accent;
            config.ImageProperties.ReservedLayoutSize=new CGSize((row.Hero?44:28)*App.Scale,0);
            if(this is SettingsPage or PrivacyPage or DiagnosticsPage or UpdatePage or BackupUpdatePage or SubscriptionPage)
            {
                var side=22*App.Scale;
                config.ImageProperties.MaximumSize=new CGSize(side,side);
                config.ImageProperties.ReservedLayoutSize=new CGSize(28*App.Scale,side);
                config.ImageToTextPadding=12;
            }
        }
        var background=UIBackgroundConfiguration.ListGroupedCellConfiguration;
        background.BackgroundColor=row.Hero||outgoing||row.Highlighted?App.Accent.ColorWithAlpha(row.Hero?.14f:.12f):UIColor.SecondarySystemGroupedBackground;
        if(row.Sent!=null)
        {
            background.CornerRadius=16;
            background.BackgroundInsets=new NSDirectionalEdgeInsets(3,outgoing?36:0,3,outgoing?0:36);
            config.DirectionalLayoutMargins=new NSDirectionalEdgeInsets(14,outgoing?50:14,14,outgoing?14:50);
        }
        ConfigureRow(row,config,background);
        cell.BackgroundConfiguration=background;
        cell.ContentConfiguration=config;
        cell.AccessibilityIdentifier=row.Toggle??row.Symbol;
        if(row.Toggle!=null)
        {
            string key=row.Toggle;
            if(!switches.TryGetValue(key,out var toggle))
            {
                toggle=new UISwitch();
                switches.Add(key,toggle);
                toggle.ValueChanged+=(_,_)=>SetSwitch(key,toggle);
            }
            toggle.AccessibilityLabel=row.Title;
            toggle.AccessibilityHint=row.Detail;
            toggle.OnTintColor=App.Accent;
            if(!toggle.Tracking&&!changing.Contains(key))toggle.SetState(Settings.B(key),false);
            cell.AccessoryView=toggle;
        }
        else if(row.Progress is double progress)
        {
            var bar=new UIProgressView(UIProgressViewStyle.Default){Frame=new CGRect(0,0,64,4),ProgressTintColor=App.Accent};
            bar.Progress=(float)Math.Clamp(progress,0,1);
            bar.AccessibilityLabel=L.T("进度");cell.AccessoryView=bar;
        }
        if(row.Thumbnail is {Length:>0}||row.FileId!=null)_=Thumbnail(cell,row,indexPath);
        return cell;
    }
    protected async Task Thumbnail(UITableViewCell cell,Row row,NSIndexPath path)
    {
        string? data=row.Thumbnail;
        if(data==null)
        {
            var result=await App.Call(new{type="preview-thumbnails",items=new[]{new{taskId=row.ThumbnailTask,fileId=row.FileId}}},false);
            data=result.Items("thumbnails").FirstOrDefault().S("source");
        }
        if(string.IsNullOrEmpty(data)||data.Length>180000||!data.StartsWith("data:image/",StringComparison.Ordinal))return;
        try
        {
            using var encoded=NSData.FromArray(Convert.FromBase64String(data[(data.IndexOf(',')+1)..]));
            using var image=UIImage.LoadFromData(encoded);
            if(image==null||!IsViewLoaded||path.Section>=groups.Length||path.Row>=groups[path.Section].Rows.Length||
               groups[path.Section].Rows[path.Row].ThumbnailTask!=row.ThumbnailTask||groups[path.Section].Rows[path.Row].FileId!=row.FileId)return;
            if(cell is ChatBubbleCell bubble){bubble.Preview(row,image);return;}
            if(cell.ContentConfiguration is not UIListContentConfiguration config||groups[path.Section].Rows[path.Row]!=row)return;
            config.Image=image;
            config.ImageProperties.MaximumSize=new CGSize(52,52);
            config.ImageProperties.CornerRadius=9;
            config.ImageProperties.ReservedLayoutSize=new CGSize(52,52);
            cell.ContentConfiguration=config;
        }
        catch(FormatException){}
    }
    private async void SetSwitch(string key,UISwitch toggle)
    {
        if(!changing.Add(key))return;
        toggle.Enabled=false;
        try
        {
            if(key=="history"&&!toggle.On)
            {
                toggle.SetState(true,true);
                Confirm(L.T("关闭记录保存？"),L.T("这将删除已保存的聊天及传输记录。接收的文件会保留。"),L.T("关闭并删除记录"),
                    ()=>_ = App.Call(new{type="setting",key,value=false}));
            }
            else await App.Call(new {type="setting",key,value=toggle.On});
        }
        finally
        {
            changing.Remove(key);toggle.Enabled=true;
            toggle.SetState(App.Settings.B(key),true);
        }
    }
}
