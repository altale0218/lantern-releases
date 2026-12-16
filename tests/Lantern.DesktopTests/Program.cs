using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Reflection;
using System.Text.Json;
using System.IO;
using Lantern.AppLogic;
using Lantern.Windows;

// Offscreen fixture: no listener, live profile or clipboard.
static class Program
{
    static JsonElement J(object o)=>JsonSerializer.SerializeToElement(o,AppController.Json);
    const string id="00000000000000000000000000000001";
    static object Job(int i,string direction,string name,string state,int done)=>new{
        id="task"+i,kind="files",conversationKey="demo",peerId=id,peer="Studio PC",name,direction,state,total=24500000,completed=done,speed=5120000,
        created="2026-01-01 14:30:00",files=new[]{new{id="file1",name,size=24500000,completed=done,canOpen=true,mime="text/plain"}}
    };
    static JsonElement Fixture(string theme,int scale,int font,int n=12000000)=>J(new{
        self=new{name="工作室电脑",platform="Windows"},address="192.0.2.1",port=53319,settings=new AppSettings{Theme=theme,UiScale=scale,FontScale=font},
        inbox="Downloads",systemTheme=theme,ota=new{phase="current"},speedTest=new{phase="completed",message="已完成",peerName="Studio PC"},
        devices=new[]{new{id,conversationKey="demo",name="Studio PC",platform="Windows",trusted=true,online=true,connectionLabel="在线 · 已验证"},
        new{id="demo-two",conversationKey="alt",name="演示设备 · 一段较长的设备名称用于检查窄窗口下的显示",platform="Android",trusted=true,online=false,connectionLabel="离线"},
        new{id="demo-three",conversationKey="",name="示例 iPad",platform="iPadOS",trusted=false,online=true,connectionLabel="等待配对"}},
        tasks=new object[]{
            Job(0,"receive","设计交付清单.pdf","transferring",n),
            new{id="chat",kind="text",chatText="这是一条虚构的测试消息。",conversationKey="demo",peerId=id,peer="Studio PC",created="2026-01-01 14:31:00",direction="send",state="completed",completed=1,total=1,files=Array.Empty<object>()},
            Job(1,"send","Planning-notes.txt","completed",24500000),
            Job(2,"receive",new string('W',64)+".docx","failed",0)}
    });
    static IEnumerable<T> All<T>(DependencyObject node) where T:DependencyObject
    {
        if(node is T t)yield return t;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            foreach(var child in All<T>(VisualTreeHelper.GetChild(node,i)))yield return child;
    }
    static void Drain(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
    }
    [STAThread]static void Main(string[] args)
    {
        _=new Application();Directory.CreateDirectory(args[0]);
        var type=typeof(MainWindow).Assembly.GetType("Lantern.Windows.DesktopView")!;
        const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        var actions=new List<JsonElement>();
        var pane=(Grid)Activator.CreateInstance(type,flags,null,new object[]{
            (Func<object,Task<JsonElement>>)(c=>{actions.Add(J(c));return Task.FromResult(J(new{ok=true}));}),
            (Func<string[]?,bool,Task<JsonElement>>)((_,_)=>Task.FromResult(J(new{ok=true,selectionId="revision",selection=new[]{new{id="0",name="示例.txt",size=2048}}}))),
            (Action<bool,Color>)((_,_)=>{})},null)!;
        object? Call(string name,params object?[] a)=>type.GetMethod(name,flags)!.Invoke(pane,a);
        void Go(string name,string key="")=>Call("Go",name,key,false,0d);
        Button Find(string title)=>All<Button>(pane).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)==title);
        void Click(string title)=>Find(title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int count=0;
        foreach(var (w,h,scale,font,theme) in new[]{(1120,780,100,100,"light"),(760,650,100,125,"dark"),(660,500,150,150,"light"),(1200,800,90,90,"dark")})
        {
            var size=new Size(w,h);
            void Layout(){pane.Measure(size);pane.Arrange(new Rect(size));pane.UpdateLayout();}
            void Capture(string page)
            {
                Layout();Drain(285);Layout();
                var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(pane);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var f=File.Create(Path.Combine(args[0],w+"-"+page+".png"));encoder.Save(f);
                if(All<TextBlock>(pane).Count(t=>t.ActualHeight>0)<5)throw new Exception("Empty "+page);
                count++;
            }
            Call("Update",Fixture(theme,scale,font));Layout();
            foreach(string name in new[]{"transfer","progress","history","settings","updates","pair","guide","privacy","speed","device","chat"})
            {
                Go(name,name=="chat"?"demo":name is "device" or "speed"?id:"");Capture(name);
                if(name=="progress")
                {
                    Click("全部展开");Capture("expanded");Click("全部合并");Drain(260);Layout();
                    Click("文件详情");Drain(300);Layout();
                    var button=Find("收起详情");
                    Call("Update",Fixture(theme,scale,font,18000000));Layout();
                    if(!All<Button>(pane).Contains(button))throw new Exception("Rebuilt live task");
                    foreach(var caption in new[]{"发送","接收","全部","发送","全部"}){Click(caption);Layout();Drain(32);}
                    Capture("rapid");Click("全部合并");Drain(280);
                }
                if(name=="updates")
                {
                    if(All<ComboBox>(pane).Any())throw new Exception("Legacy selector visible");
                    Click("更新源 · 自动选择");Capture("sources");
                    if(!All<Button>(pane).Any(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="GitHub"))throw new Exception("No providers");
                    Click("GitHub");Drain(230);Layout();
                    if(!actions.Any(x=>x.GetProperty("type").ToString()=="ota-options"&&x.GetProperty("source").ToString()=="github"))throw new Exception("Source action missing");
                }
                if(name=="chat")
                {
                    if(!All<StackPanel>(pane).Any(v=>v.ContextMenu?.Items.OfType<MenuItem>().Any(x=>x.Header.ToString()=="复制消息")==true))
                        throw new Exception("Missing message actions");
                    var input=All<TextBox>(pane).First(x=>x.AcceptsReturn);input.Text="草稿";
                    Call("Update",Fixture(theme,scale,font,19000000));Layout();
                    if(input.Text!="草稿"||!All<TextBox>(pane).Contains(input))throw new Exception("Draft lost");
                }
            }
            Go("transfer");Layout();Click("选择文件");Capture("send");
            var target=All<CheckBox>(pane).First(x=>x.IsEnabled);
            target.IsChecked=true;target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var send=Find("确认发送");
            if(!send.IsEnabled)throw new Exception("Disabled target");
            Click("确认发送");
            if(!actions.Any(x=>x.GetProperty("type").ToString()=="send"&&x.GetProperty("selectionId").ToString()=="revision"))throw new Exception("Missing selection guard");
        }
        Go("progress");
        void Arrange(){pane.Measure(new Size(1100,750));pane.Arrange(new Rect(0,0,1100,750));pane.UpdateLayout();}
        var demo=System.Text.Json.Nodes.JsonNode.Parse(Fixture("light",100,100).GetRawText())!;
        var rows=new System.Text.Json.Nodes.JsonArray();
        for(int i=0;i<1000;i++)rows.Add(System.Text.Json.Nodes.JsonNode.Parse(J(Job(i,i%2==0?"send":"receive",$"Demo {i}.txt",i==0?"transferring":"completed",1000)).GetRawText()));
        demo["tasks"]=rows;
        Call("Update",J(demo));Arrange();Drain(300);Arrange();
        var retained=Find("文件详情");
        var metric=All<TextBlock>(pane).First(v=>v.Text=="任务总大小");
        var samples=new List<double>();
        for(int sample=0;sample<40;sample++)
        {
            rows[0]!["completed"]=sample*100000;
            var data=J(demo);
            var watch=System.Diagnostics.Stopwatch.StartNew();Call("Update",data);Arrange();watch.Stop();
            samples.Add(watch.Elapsed.TotalMilliseconds);
            if(!All<Button>(pane).Contains(retained)||!All<TextBlock>(pane).Contains(metric))throw new Exception("Recreated task or summary");
        }
        samples.Sort();
        Console.WriteLine($"1000 fixture rows, 40 data/layout ticks median {samples[20]:F1}ms p95 {samples[37]:F1}ms");
        Console.WriteLine($"PASS {count} native WPF scenes, draft, live progress, rapid filters and send revision");
    }
}
