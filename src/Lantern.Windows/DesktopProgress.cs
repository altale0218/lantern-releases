using L = Lantern.Core.UiText;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Text;
using static Lantern.Core.UiText;

namespace Lantern.Windows;

internal sealed partial class DesktopView
{
    int limit=40;
    string filter="";
    bool editing;
    readonly HashSet<string> expanded=new(),chosen=new();
    readonly Dictionary<string,int> fileLimits=new();
    void More(int count)
    {
        if(count>limit)Part("more",count-limit,()=>Btn(T("加载更多任务")+"  ·  "+(count-limit),()=>{limit+=40;Paint(true);}));
    }
    FrameworkElement FilterBar()
    {
        string[] directions=["","send","receive"];
        string[] labels=[T("全部"),L.SendFilter,L.ReceiveFilter];
        var layer=new Grid();
        var marker=new Border{Background=surface,CornerRadius=new(9),HorizontalAlignment=HorizontalAlignment.Left};
        var slide=new TranslateTransform();marker.RenderTransform=slide;
        var buttons=new UniformGrid{Columns=3};
        layer.Children.Add(marker);layer.Children.Add(buttons);
        var texts=new List<TextBlock>();
        void Select(bool animateChange)
        {
            var target=Array.IndexOf(directions,filter);
            marker.Width=layer.ActualWidth/3;
            var from=slide.X;
            slide.BeginAnimation(TranslateTransform.XProperty,null);
            slide.X=marker.Width*target;
            if(animateChange)Tween(slide,TranslateTransform.XProperty,from,slide.X,210);
            for(int i=0;i<3;i++)texts[i].Foreground=i==target?accent:muted;
        }
        for(int index=0;index<3;index++)
        {
            int number=index;
            var b=Btn(labels[index],()=>{
                if(filter==directions[number])return;
                filter=directions[number];chosen.Clear();limit=40;Select(true);Paint(true);
            },plain:true);
            b.Padding=Pad(4,6);texts.Add((TextBlock)b.Content);buttons.Children.Add(b);
        }
        layer.SizeChanged+=(_,_)=>Select(false);
        return Box(layer,edge,3,12,false);
    }
    void Progress()
    {
        var jobs=ProgressSummary.Filtered(tasks,filter);
        var summary=ProgressSummary.From(jobs,filter);
        var visible=jobs.Take(limit).ToArray();
        var entries=summary.Metrics(Bytes);
        Part("stats",0,()=>{
            var labels=entries.Select(m=>Txt(m.Value,18,ink,true)).ToArray();
            var hints=entries.Select(m=>Txt(m.Hint,12,muted)).ToArray();
            var tiles=Tiles(contentWidth<760*font?2:4,entries.Select((m,index)=>{
                var value=labels[index];
                Typography.SetNumeralAlignment(value,FontNumeralAlignment.Tabular);
                return (FrameworkElement)Box(Col(Txt(m.Label,12.5,muted),MarginOf(value,top:5,bottom:4),hints[index]),padding:14);
            }).ToArray());
            tiles.Tag=(labels,hints);
            return tiles;
        });
        var (values,captions)=((TextBlock[],TextBlock[]))((Grid)slots["stats"].Child).Tag;
        for(int i=0;i<entries.Length;i++)
        {
            if(values[i].Text!=entries[i].Value)values[i].Text=entries[i].Value;
            if(captions[i].Text!=entries[i].Hint)captions[i].Text=entries[i].Hint;
        }
        values[2].Foreground=summary.Speed>0?accent:ink;
        bool collapse=visible.Any(t=>expanded.Contains(t.S("id")));
        Part("tools",(jobs.Length,editing,collapse,filter,limit),()=>{
            var tools=Flow(IconButton(T("统计说明"),"\uE946",()=>Info(T("统计说明"),ProgressSummary.Explanation)),
                Btn(editing?T("完成"):T("批量管理"),Edit));
            if(!editing&&visible.Length>0)tools.Children.Add(Btn(visible.Length<jobs.Length?
                (collapse?T("合并已显示"):T("展开已显示")):(collapse?T("全部合并"):T("全部展开")),()=>{
                    foreach(var item in ProgressSummary.Filtered(tasks,filter).Take(limit))
                        if(collapse)expanded.Remove(item.S("id"));else expanded.Add(item.S("id"));
                    Paint(true);
                },plain:true));
            var label=Txt(T("传输任务")+"  "+jobs.Length,16,ink,true);
            return narrow?Col(label,tools):Line(null,label,tools);
        });
        Part("filters",0,FilterBar);
        if(editing)Batch(visible);
        if(jobs.Length==0)Part("empty",filter,()=>Box(Copy(T("暂无传输任务"),filter==""?T("去选择文件"):T("查看全部任务"))));
        foreach(var job in visible)
        {
            string id=job.S("id");
            var item=ProgressItem.From(job,Bytes);
            bool open=!editing&&expanded.Contains(id);
            string slot="job:"+id;
            // Byte updates only change the live meter, preserving keyboard focus and the disclosure animation.
            Part(slot,(item.Name,item.Caption,item.State,item.Spec,open,editing,chosen.Contains(id)),()=>TaskCard(job,item,open));
            if(slots[slot].Child is Border {Tag:Action<ProgressItem> bind})bind(item);
            if(open)
                Part("detail:"+id,(job.At("files").GetRawText(),fileLimits.GetValueOrDefault(id),job.S("folder")),()=>FileList(job));
        }
        More(jobs.Length);
    }
    void Edit(){editing=!editing;chosen.Clear();Paint(true);}
    void Batch(JsonElement[] items)
    {
        var eligible=items.Where(t=>t.Done()).Select(t=>t.S("id")).ToHashSet();
        chosen.IntersectWith(eligible);
        Part("batch",(chosen.Count,string.Join(",",eligible)),()=>Flow(
            Btn((chosen.Count>0?T("取消全选"):T("选择已显示的结束任务（最多 500 条）")),()=>{
                if(chosen.Count>0)chosen.Clear();else chosen.UnionWith(eligible.Take(500));Paint();
            }),Btn(T("删除选中记录")+"  "+chosen.Count,()=>RemoveRecords(chosen.ToArray()),danger:true)));
    }
    Button Check(string id)
    {
        bool selected=chosen.Contains(id);
        return Btn(selected?T("取消选择"):T("选择记录"),()=>{
            if(!chosen.Remove(id)&&chosen.Count<500)chosen.Add(id);Paint();
        },selected?"\uE73E":"\uE739",selected);
    }
    void RemoveRecords(string[] ids)
    {
        if(ids.Length==0)return;
        Confirm(F($"删除 {ids.Length} 条记录？"),T("删除后无法恢复，已保存的文件会保留。"),T("删除记录"),async ()=>{
            if((await Run(new{type="delete-records",ids,confirmed=true})).B("ok")){
                chosen.Clear();expanded.ExceptWith(ids);editing=false;Paint(true);
            }
        });
    }
    FrameworkElement TaskCard(JsonElement job,ProgressItem item,bool open)
    {
        string id=item.Id;
        var status=Box(Txt(item.Status,12,item.Failed?red:accent,true),tint,6,9,false);
        var top=Line(Avatar(item.Sent?"\uE898":"\uE896"),Copy(item.Name,item.Caption+"   ·   "+item.Spec),status);
        var background=Box(new Grid(),edge,0,3,false);background.Height=5;
        var fraction=new ScaleTransform(item.Ratio,1);
        var fill=Box(new Grid(),item.Failed?red:accent,0,3,false);fill.RenderTransform=fraction;
        var bar=new Grid();bar.Children.Add(background);bar.Children.Add(fill);
        var amount=Txt("",13,muted);var note=Txt("",13,item.Failed?red:muted);
        var stack=Col(top,MarginOf(bar,top:14,bottom:7),amount,note);
        var commands=Flow();
        if(editing){if(job.Done())commands.Children.Add(Check(id));}
        else
        {
            if(item.State is "transferring" or "paused")commands.Children.Add(Btn(item.State=="paused"?T("继续传输"):T("暂停传输"),()=>Do(new{type="pause",id})));
            if(!job.Done())commands.Children.Add(Btn(T("取消"),()=>Confirm(T("取消"),item.Name,T("确定"),()=>Run(new{type="cancel",id}))));
            if(item.State=="failed"&&item.Sent)commands.Children.Add(Btn(T("重试发送"),()=>_=Retry(id),"\uE72C"));
            if(job.S("folder")!=""&&!item.Sent&&item.State=="completed")commands.Children.Add(Btn(T("打开保存目录"),()=>Do(new{type="open-folder",id}),"\uE8B7",plain:true));
            commands.Children.Add(Btn(open?T("收起详情"):T("文件详情"),()=>{
                if(!expanded.Remove(id))expanded.Add(id);Paint(true);
            },open?"\uE70E":"\uE70D",plain:true));
            if(job.Done())commands.Children.Add(IconButton(T("删除记录"),"\uE74D",()=>RemoveRecords([id])));
        }
        stack.Children.Add(MarginOf(commands,top:7));
        var card=Box(stack);
        card.Tag=(ProgressItem current)=>{
            if(Math.Abs(current.Ratio-fraction.ScaleX)>.00001){
                double prior=fraction.ScaleX;fraction.ScaleX=current.Ratio;
                Tween(fraction,ScaleTransform.ScaleXProperty,prior,current.Ratio,210);
            }
            var caption=current.Amount+"    ·    "+current.Ratio.ToString("P0");
            if(amount.Text!=caption)amount.Text=caption;
            if(note.Text!=current.Note)note.Text=current.Note;
        };
        return card;
    }
    FrameworkElement FileList(JsonElement job)
    {
        string id=job.S("id");var files=job.Items("files");
        int take=fileLimits.GetValueOrDefault(id,20);var list=Col();
        foreach(var f in files.Take(take))list.Children.Add(MarginOf(FileRow(job,f),bottom:6));
        if(take<files.Length)list.Children.Add(Btn(T("显示更多")+"  ·  "+(files.Length-take),()=>{fileLimits[id]=take+20;Paint();}));
        if(job.S("direction")=="receive"&&job.S("folder")!=""&&job.Done())
            list.Children.Add(Btn(T("删除接收文件"),()=>Confirm(T("删除此任务全部接收文件？"),T("此操作无法撤销。"),T("删除文件"),
                ()=>Run(new{type="delete-received",id,confirmed=true})),danger:true));
        return Box(list,tint,9,15,false);
    }
    static bool Document(string name)=>Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".md" or ".csv" or ".tsv" or ".json" or ".log" or ".xml" or ".ini" or ".pptx" or ".docx" or ".xlsx";
    FrameworkElement FileRow(JsonElement job,JsonElement f,bool queued=false)
    {
        string id=job.S("id"),fileId=f.S("id"),name=f.S("name");
        bool can=queued||f.B("canOpen")&&job.Done()&&(job.S("direction")=="send"||job.S("state")=="completed");
        bool media=f.S("mime").StartsWith("image/")||f.S("mime").StartsWith("video/");
        string ext=Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
        var fallback=Txt(ext.Length is >0 and <=5?ext:"FILE",11,accent,true);
        fallback.TextAlignment=TextAlignment.Center;fallback.VerticalAlignment=VerticalAlignment.Center;
        var art=Box(fallback,tint,2,10,false);art.Width=art.Height=48;
        var info=Line(MarginOf(art,right:11),Copy(name,f.B("deleted")?T("文件已删除"):Bytes(f.N("size")),14));
        var buttons=Flow();
        var menu=Popup();
        void Add(string title,string glyph,Action act,bool visible=true)
        {
            var option=new MenuItem{Header=title,Foreground=ink,Background=surface};
            option.Click+=(_,_)=>act();menu.Items.Add(option);
            if(visible)buttons.Children.Add(IconButton(title,glyph,act));
        }
        if(can&&Document(name))Add(T("文件预览"),"\uE890",()=>_=Preview(job,f,queued));
        if(can&&!queued)
        {
            Add(T("打开文件"),"\uE8E5",()=>Do(new{type="open-file",id,fileId}));
            Add(T("打开保存目录"),"\uE8B7",()=>Do(new{type="reveal-file",id,fileId}));
            Add(T("复制"),"\uE8C8",()=>Do(new{type="copy-file",id,fileId}));
            if(job.S("direction")=="receive")
                Add(T("删除文件"),"\uE74D",()=>Confirm(T("永久删除此文件？"),name+"\n"+T("此操作无法撤销。"),T("删除文件"),
                    ()=>Run(new{type="delete-file",id,fileId,confirmed=true})),false);
        }
        if(!queued&&job.S("state")=="failed"&&job.S("direction")=="send")
            Add(T("重试发送"),"\uE72C",()=>_=Retry(id),false);
        if(!queued&&job.Done())
            Add(T("选择记录"),"\uE762",()=>{editing=true;chosen.Clear();chosen.Add(id);Paint();},false);
        if(!queued&&job.Done())Add(T("删除记录"),"\uE74D",()=>RemoveRecords([id]),false);
        var tile=Box(narrow?Col(info,buttons):Line(null,info,buttons),padding:11,radius:12);
        if(menu.Items.Count!=0)
        {
            System.Windows.Input.Stylus.SetIsPressAndHoldEnabled(tile,true);
            tile.ContextMenu=menu;tile.Focusable=true;
        }
        if(media&&Settings.B("thumbnails")&&(queued||f.B("hasPreview")))
        {
            async void Load(object sender,RoutedEventArgs args)
            {
                art.Loaded-=Load;
                var source=f.S("preview");
                if(!queued)
                {
                    var r=await Run(new{type="preview-thumbnails",items=new[]{new{taskId=id,fileId}}},false);
                    source=r.Items("thumbnails").FirstOrDefault().S("source");
                }
                if(source.Length is <24 or >524288||!source.StartsWith("data:image/",StringComparison.Ordinal))return;
                try
                {
                    using var data=new MemoryStream(Convert.FromBase64String(source[(source.IndexOf(',')+1)..]));
                    var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth=96;image.StreamSource=data;image.EndInit();image.Freeze();
                    art.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};art.Child=null;
                }
                catch(Exception e)when(e is not OutOfMemoryException){System.Diagnostics.Trace.TraceWarning(e.GetType().Name);}
            }
            art.Loaded+=Load;
        }
        return tile;
    }
    async Task Preview(JsonElement job,JsonElement f,bool queued)
    {
        var result=await Run(new{type=queued?"preview-selection":"preview-document",id=job.S("id"),
            fileId=f.S("id"),selectionId=selection.S("selectionId")});
        if(!result.B("ok")||!shell.IsEnabled)return;
        var doc=result.At("document");var text=new StringBuilder();
        foreach(var section in doc.Items("sections"))
        {
            if(section.S("title")!="")text.AppendLine(section.S("title"));
            text.AppendLine(section.S("text"));
            foreach(var row in section.Items("rows"))text.AppendLine(string.Join("\t",row.EnumerateArray().Select(v=>v.ToString())));
            text.AppendLine();
        }
        var field=Input(T("文件预览"),text.ToString(),true);field.IsReadOnly=true;field.MinHeight=200;field.MaxHeight=340;
        Sheet(f.S("name"),Col(Txt(doc.S("format")+(doc.B("limited")?"  ·  "+T("仅显示部分内容"):""),13,muted),MarginOf(field,top:10)),Btn(T("关闭"),Dismiss));
    }
}
