using L = Lantern.Core.UiText;
using Foundation;
using UIKit;
using static Lantern.iOS.Values;
using SavedItem=Lantern.iOS.AppleHost.SavedItem;

namespace Lantern.iOS;

// Browsing, opening and exporting do not depend on the encrypted task history.
internal sealed class ReceivedPage(LanternTabs app):NativeList(app,L.T("接收文件"))
{
    private SavedItem[] files=[],visible=[];
    private int generation,limit=60;
    private string error="",query="";
    private bool loading=true;
    private readonly UISearchController search=new((UIViewController?)null){ObscuresBackgroundDuringPresentation=false};
    protected override bool ShowDisclosure=>false;
    protected override void Buttons()
    {
        NavigationItem.RightBarButtonItem=Button("arrow.clockwise",L.T("刷新"),()=>_=Reload());
    }
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        DefinesPresentationContext=true;
        search.SearchBar.Placeholder=L.T("搜索文件名");
        search.SearchBar.TextChanged+=(_,e)=>{query=e.SearchText.Trim();limit=60;Render();};
        search.SearchBar.CancelButtonClicked+=(_,_)=>{query="";limit=60;Render();};
        NavigationItem.SearchController=search;
    }
    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        _=Reload();
    }
    internal async Task Reload()
    {
        int current=++generation;
        try
        {
            var next=await Task.Run(App.Host.ReadSavedItems);
            if(current!=generation)return;
            files=next;error="";
        }
        catch(Exception e)when(e is not OutOfMemoryException)
        {
            if(current!=generation)return;
            error=L.T("暂时无法读取，请解锁设备后刷新。");
        }
        if(current==generation){loading=false;Render();}
    }
    protected override IEnumerable<Group> Build()
    {
        var matches=files.Where(f=>f.Title.Contains(query,StringComparison.CurrentCultureIgnoreCase)).ToArray();
        visible=matches.Take(limit).ToArray();
        var rows=visible.Select(f=>new Row("doc",f.Title,
            Bytes(f.Size)+"   ·   "+f.Written.ToLocalTime().ToString("yyyy/MM/dd HH:mm"),()=>_=Use(f,"open"),
            ThumbnailTask:f.Path)).ToList();
        if(rows.Count==0)rows.Add(new("folder",loading?L.T("正在读取"):query==""?L.T("暂无接收文件"):L.T("没有匹配的文件")));
        if(matches.Length>limit)rows.Add(new("",L.T("显示更多"),L.F($"还有 {matches.Length-limit} 个文件"),()=>{limit+=60;Render();}));
        yield return new(L.F($"{matches.Length} 个文件"),rows.ToArray(),error!=""?error:App.Host.ReceiveLocation+L.T("\n删除传输记录不会删除这里的文件。"));
    }
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath path)
    {
        var cell=base.GetCell(tableView,path);
        if(path.Row>=visible.Length)return cell;
        var item=visible[path.Row];
        var more=new UIButton(UIButtonType.System)
        {
            Frame=new CoreGraphics.CGRect(0,0,44,44),AccessibilityLabel=L.T("管理 ")+item.Title,ShowsMenuAsPrimaryAction=true
        };
        more.SetImage(UIImage.GetSystemImage("ellipsis.circle"),UIControlState.Normal);
        var save=UIAction.Create(L.T("另存到“文件”"),UIImage.GetSystemImage("square.and.arrow.up"),null,a=>{_=Use(item,"save");});
        var remove=UIAction.Create(L.T("删除文件"),UIImage.GetSystemImage("trash"),null,a=>
            Confirm(L.T("删除接收文件？"),item.Title+L.T("\n文件将从本机删除，无法撤销。"),L.T("删除"),()=>_=Use(item,"delete")));
        remove.Attributes=UIMenuElementAttributes.Destructive;
        more.Menu=UIMenu.Create([save,remove]);
        cell.AccessoryView=more;
        return cell;
    }
    private async Task Use(SavedItem item,string action)
    {
        try
        {
            App.Host.ValidateSavedItem(item);
            if(action=="open"){await App.Host.OpenLocalFileAsync(item.Path,false,true);return;}
            if(action=="save"){await App.Host.ExportReceivedFileAsync(item.Path);return;}
            if(action!="delete")return;
            foreach(var task in App.Tasks.Where(t=>t.S("direction")=="receive"&&t.S("folder")==Path.GetDirectoryName(item.Path)))
            {
                var file=task.Items("files").FirstOrDefault(f=>f.S("id").Length==32&&f.S("id")[..8]+"-"+f.S("name")==Path.GetFileName(item.Path));
                if(file.S("id")=="")continue;
                await App.Call(new{type="delete-file",id=task.S("id"),fileId=file.S("id"),confirmed=true});
                await Reload();return;
            }
            await App.Host.DeleteLocalFileAsync(item.Path);
            await Reload();
        }
        catch(Exception e)when(e is not OutOfMemoryException)
        {
            App.Message(L.T("文件不可用"),L.T("请检查文件是否已被移动、修改或删除。"));
            await Reload();
        }
    }
}
