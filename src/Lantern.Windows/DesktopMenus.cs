using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using static Lantern.Core.UiText;
using L = Lantern.Core.UiText;

namespace Lantern.Windows;

internal sealed partial class DesktopView
{
    readonly Grid flyout=new(){Visibility=Visibility.Collapsed,Background=Brushes.Transparent};
    int menuGeneration;
    Action? restoreArrow;
    void SetupMenus()
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Lantern;component/DesktopTheme.xaml",UriKind.Relative)});
        Children.Add(flyout);
        flyout.MouseLeftButtonDown+=(_,e)=>{if(e.OriginalSource==flyout){CloseChoices();e.Handled=true;}};
        KeyboardNavigation.SetTabNavigation(flyout,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(flyout,KeyboardNavigationMode.Cycle);
        flyout.PreviewKeyDown+=(_,e)=>{
            if(e.Key is Key.Up or Key.Down&&Keyboard.FocusedElement is UIElement current)
            {
                current.MoveFocus(new TraversalRequest(e.Key==Key.Up?FocusNavigationDirection.Previous:FocusNavigationDirection.Next));
                e.Handled=true;
            }
        };
    }
    void CloseChoices(bool now=false,Action? after=null)
    {
        if(flyout.Visibility!=Visibility.Visible)return;
        int generation=++menuGeneration;
        restoreArrow?.Invoke();restoreArrow=null;
        void Finish()
        {
            if(generation!=menuGeneration)return;
            flyout.Children.Clear();flyout.Visibility=Visibility.Collapsed;after?.Invoke();
        }
        if(now||!Motion||flyout.Children.Count==0){Finish();return;}
        var panel=(FrameworkElement)flyout.Children[0];
        panel.IsHitTestVisible=false;
        if(panel.RenderTransform is ScaleTransform scaleY)Tween(scaleY,ScaleTransform.ScaleYProperty,1,.91,120);
        panel.Opacity=0;Tween(panel,OpacityProperty,1,0,120,Finish);
    }
    FrameworkElement Options(string title,string selected,(string Key,string Label)[] options,Action<string> change)
    {
        var arrow=Symbol("\uE70D",13,muted);var spin=new RotateTransform();
        arrow.RenderTransformOrigin=new Point(.5,.5);arrow.RenderTransform=spin;
        var label=options.FirstOrDefault(o=>o.Key==selected).Label??selected;
        Button? control=null;
        void Show()
        {
            if(control==null||!shell.IsEnabled||flyout.Visibility==Visibility.Visible)return;
            control.BringIntoView();UpdateLayout();
            ++menuGeneration;
            var origin=control.TranslatePoint(new Point(0,0),this);
            double topSpace=Math.Max(0,origin.Y-16),bottomSpace=Math.Max(0,ActualHeight-origin.Y-control.ActualHeight*scale-16);
            double width=Math.Min(Math.Max(120,ActualWidth-28),Math.Max(220,control.ActualWidth*scale));
            var rows=Col();
            Button? active=null;
            foreach(var opt in options)
            {
                bool current=opt.Key==selected;
                var item=Btn(opt.Label,()=>{
                    CloseChoices(after:()=>{
                        if(!current&&shell.IsEnabled&&control.IsEnabled)change(opt.Key);
                    });
                },plain:true);
                item.MinHeight=38;item.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                item.Content=Line(null,Txt(opt.Label,14,current?accent:ink,current),current?Symbol("\uE73E",14):null);
                item.Background=current?tint:Brushes.Transparent;
                item.MouseEnter+=(_,_)=>item.Background=current?tint:hover;
                item.MouseLeave+=(_,_)=>item.Background=current?tint:Brushes.Transparent;
                if(current)active=item;
                rows.Children.Add(item);
            }
            var panel=Box(Scroller(rows),surface,6,14);
            panel.Width=width;panel.MaxHeight=Math.Max(110,Math.Min(390,Math.Max(topSpace,bottomSpace)));
            panel.Measure(new Size(width,panel.MaxHeight));
            double h=panel.DesiredSize.Height;
            bool above=bottomSpace<h&&topSpace>bottomSpace;
            var x=Math.Clamp(origin.X+control.ActualWidth*scale-width,10,Math.Max(10,ActualWidth-width-10));
            var y=above?origin.Y-h-5:origin.Y+control.ActualHeight*scale+5;
            panel.Margin=new Thickness(x,Math.Clamp(y,6,Math.Max(6,ActualHeight-h-6)),0,0);
            panel.HorizontalAlignment=HorizontalAlignment.Left;panel.VerticalAlignment=VerticalAlignment.Top;
            panel.Effect=new DropShadowEffect{Color=Colors.Black,BlurRadius=17,ShadowDepth=3,Opacity=dark?.29:.13};
            var stretch=new ScaleTransform(1,1);
            panel.RenderTransformOrigin=new Point(.5,above?1:0);panel.RenderTransform=stretch;
            flyout.Children.Add(panel);flyout.Visibility=Visibility.Visible;
            spin.Angle=180;Tween(spin,RotateTransform.AngleProperty,0,180,190);
            Tween(stretch,ScaleTransform.ScaleYProperty,.86,1,225);
            Tween(panel,OpacityProperty,0,1,155);
            restoreArrow=()=>{spin.Angle=0;Tween(spin,RotateTransform.AngleProperty,180,0,160);control.Focus();};
            (active??rows.Children[0]).Focus();
        }
        control=Btn(label,Show,plain:true);
        control.Content=Line(null,MarginOf(Txt(label,14,ink),right:16),arrow);
        control.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        control.HorizontalAlignment=HorizontalAlignment.Right;control.MinWidth=168;control.MaxWidth=265;
        control.Background=canvas;control.BorderThickness=new Thickness(1);control.BorderBrush=edge;
        control.ToolTip=title;AutomationProperties.SetName(control,title+" · "+label);
        control.KeyDown+=(_,e)=>{if(e.Key==Key.Down){Show();e.Handled=true;}};
        return control;
    }
    ContextMenu Popup()
    {
        var menu=new ContextMenu{Background=surface,Foreground=ink,BorderBrush=edge,FontSize=14*font};
        menu.Style=(Style)FindResource(typeof(ContextMenu));
        menu.ItemContainerStyle=(Style)FindResource(typeof(MenuItem));
        menu.Resources["HoverFill"]=hover;
        menu.Opened+=(_,_)=>{
            if(!Motion)return;
            menu.RenderTransformOrigin=new Point(.5,0);
            var scaleY=new ScaleTransform(1,1);menu.RenderTransform=scaleY;
            Tween(scaleY,ScaleTransform.ScaleYProperty,.88,1,190);Tween(menu,OpacityProperty,.15,1,145);
        };
        return menu;
    }
    void MessageMenu(FrameworkElement bubble,JsonElement job)
    {
        var menu=Popup();var id=job.S("id");
        void Add(string label,Action action,bool danger=false)
        {
            var entry=new MenuItem{Header=label,Foreground=danger?red:ink};
            entry.Click+=(_,_)=>{if(tasks.Any(t=>t.S("id")==id&&t.S("conversationKey")==key))action();};
            menu.Items.Add(entry);
        }
        if(job.S("kind")=="text")Add(T("复制消息"),()=>CopyText(job.S("chatText")));
        if(job.S("state")=="failed"&&job.S("direction")=="send")
            Add(T("重试发送"),()=>{if(job.S("kind")=="text")Do(new{type="chat-retry",id});else _=Retry(id);});
        if(job.Done())
        {
            Add(T("选择记录"),()=>{editing=true;chosen.Clear();chosen.Add(id);Paint();});
            Add(T("删除记录"),()=>RemoveRecords([id]),true);
        }
        if(menu.Items.Count==0)return;
        Stylus.SetIsPressAndHoldEnabled(bubble,true);
        bubble.ContextMenu=menu;bubble.Focusable=true;
    }
}
