using Android.Content;
using Android.Graphics;
using Android.Views;
using Path = Android.Graphics.Path;

namespace Lantern.AndroidApp;

// A single 24-unit grid keeps icon strokes and baselines consistent across densities.
internal sealed class Glyph(Context context,string shape,Color color):View(context)
{
    private readonly Paint pen=new(PaintFlags.AntiAlias){Color=color,StrokeCap=Paint.Cap.Round,StrokeJoin=Paint.Join.Round};
    protected override void OnDraw(Canvas c)
    {
        base.OnDraw(c);
        float scale=Math.Min(Width,Height)/24f;
        c.Save();c.Translate((Width-24*scale)/2,(Height-24*scale)/2);c.Scale(scale,scale);
        pen.StrokeWidth=1.85f;pen.SetStyle(Paint.Style.Stroke!);
        void Line(float x,float y,float a,float b)=>c.DrawLine(x,y,a,b,pen);
        void Box(float x,float y,float a,float b,float r=2)=>c.DrawRoundRect(x,y,a,b,r,r,pen);
        void Ring(float x,float y,float r)=>c.DrawCircle(x,y,r,pen);
        void Dot(float x,float y)=>c.DrawPoint(x,y,pen);
        void Right(float x,float y,int direction=1){Line(x,y,x-4*direction,y-4);Line(x,y,x-4*direction,y+4);}
        switch(shape)
        {
            case "plane":
                using(var p=new Path())
                {
                    p.MoveTo(2,10);p.LineTo(22,2);p.LineTo(14,22);p.LineTo(10,14);p.Close();
                    c.DrawPath(p,pen);Line(10,14,22,2);
                }
                break;
            case "transfer":Line(3,7,20,7);Right(20,7);Line(4,17,21,17);Right(4,17,-1);break;
            case "progress":Box(3,12,7,21,1.3f);Box(10,7,14,21,1.3f);Box(17,3,21,21,1.3f);break;
            case "chat":
                using(var p=new Path()){p.MoveTo(6,4);p.LineTo(18,4);p.QuadTo(21,4,21,7);p.LineTo(21,15);p.QuadTo(21,18,18,18);p.LineTo(10,18);p.LineTo(5,21);p.LineTo(5,18);p.QuadTo(3,18,3,15);p.LineTo(3,7);p.QuadTo(3,4,6,4);c.DrawPath(p,pen);}
                Dot(8,11);Dot(12,11);Dot(16,11);break;
            case "settings":Ring(12,12,7.5f);Ring(12,12,3);for(int i=0;i<8;i++){Line(12,2,12,4);c.Rotate(45,12,12);}break;
            case "info":Ring(12,12,9);Line(12,11,12,16);Dot(12,7.5f);break;
            case "plus":Line(5,12,19,12);Line(12,5,12,19);break;
            case "chevron":Right(14,12);break;
            case "back":Line(4,12,20,12);Line(4,12,11,5);Line(4,12,11,19);break;
            case "refresh":c.DrawArc(4,4,20,20,-55,293,false,pen);Line(18,3,18,9);Line(12,9,18,9);break;
            case "update":Line(12,3,12,15);Line(7,10,12,15);Line(17,10,12,15);Line(4,16,4,20);Line(20,16,20,20);Line(4,20,20,20);break;
            case "upload":Line(12,3,12,15);Line(7,8,12,3);Line(17,8,12,3);Line(4,16,4,20);Line(20,16,20,20);Line(4,20,20,20);break;
            case "phone":Box(6,2,18,22,2.5f);Line(11,18,13,18);break;
            case "tablet":Box(2,5,22,19);Line(10,16,14,16);break;
            case "desktop":Box(2,4,22,17);Line(12,17,12,21);Line(8,21,16,21);break;
            case "check":Line(4,12,10,18);Line(10,18,20,6);break;
            case "wifi":c.DrawArc(0,5,24,29,222,96,false,pen);c.DrawArc(5,10,19,24,222,96,false,pen);Dot(12,17);break;
            case "folder":Box(2,7,22,20);Line(3,7,3,4);Line(3,4,9,4);Line(9,4,12,7);break;
            case "lock":Box(5,10,19,21);c.DrawArc(8,3,16,11,180,180,false,pen);Line(8,7,8,10);Line(16,7,16,10);Line(12,14,12,16);break;
            case "speed":c.DrawArc(3,6,21,24,160,220,false,pen);Line(12,15,16,10);Ring(12,15,1);break;
            case "trash":Box(6,6,18,21);Line(4,6,20,6);Line(10,3,14,3);Line(10,10,10,17);Line(14,10,14,17);break;
            case "search":Ring(10,10,7);Line(15,15,21,21);break;
            case "more":pen.StrokeWidth=3;Dot(5,12);Dot(12,12);Dot(19,12);break;
            case "photo":Box(2,4,22,20);Ring(8,9,1.5f);Line(3,18,9,13);Line(9,13,12,16);Line(12,16,17,11);Line(17,11,21,15);break;
            case "bell":c.DrawArc(6,4,18,16,180,180,false,pen);Line(6,10,4,17);Line(18,10,20,17);Line(4,17,20,17);Line(11,21,13,21);break;
            case "appearance":
                Ring(12,12,9);
                pen.SetStyle(Paint.Style.Fill!);c.DrawArc(3,3,21,21,90,180,true,pen);break;
            case "font":
                Line(2,19,8,5);Line(8,5,14,19);Line(4,14,12,14);
                Line(15,19,18.5f,10);Line(18.5f,10,22,19);Line(16,16,21,16);break;
            case "spacing":
                Line(3,3,21,3);Line(3,21,21,21);Line(12,6,12,18);
                Line(9,9,12,6);Line(15,9,12,6);Line(9,15,12,18);Line(15,15,12,18);break;
            case "layers":
                Line(3,8,12,3);Line(12,3,21,8);Line(21,8,12,13);Line(12,13,3,8);
                for(int y=12;y<=16;y+=4){Line(3,y,12,y+5);Line(12,y+5,21,y);}break;
            case "shield":
                using(var p=new Path())
                {
                    p.MoveTo(12,2);p.LineTo(20,5);p.LineTo(20,11);p.QuadTo(20,17,12,22);
                    p.QuadTo(4,17,4,11);p.LineTo(4,5);p.Close();c.DrawPath(p,pen);
                    Line(8.5f,11.5f,11,14);Line(11,14,15.5f,9.5f);
                }
                break;
            case "palette":Ring(12,12,9);pen.StrokeWidth=3;Dot(7,11);Dot(11,7);Dot(16,9);Dot(16,15);break;
            case "pause":Line(8,5,8,19);Line(16,5,16,19);break;
            case "stop":Box(5,5,19,19,4);break;
            case "radio":Ring(12,12,2);for(int i=0;i<2;i++){c.DrawArc(6,6,18,18,-42,84,false,pen);c.DrawArc(2,2,22,22,-42,84,false,pen);c.Rotate(180,12,12);}break;
            default:Box(5,2,19,22);Line(9,9,15,9);Line(9,13,15,13);Line(9,17,12,17);break;
        }
        c.Restore();
    }
    protected override void Dispose(bool disposing){if(disposing)pen.Dispose();base.Dispose(disposing);}
}

internal sealed class FlightArt(Context context,Color ink):View(context)
{
    protected override void OnDraw(Canvas c)
    {
        base.OnDraw(c);
        float d=Math.Min(Width/108f,Height/86f);
        c.Save();c.Scale(d,d);
        using var brush=new Paint(PaintFlags.AntiAlias){StrokeWidth=1.25f,StrokeCap=Paint.Cap.Round};
        brush.SetStyle(Paint.Style.Stroke!);
        for(int i=0;i<3;i++)
        {
            brush.Color=Color.Argb(48-i*10,ink.R,ink.G,ink.B);
            c.DrawCircle(59,43,24+i*13,brush);
        }
        brush.SetStyle(Paint.Style.Fill!);brush.Color=ink;
        using var p=new Path();
        p.MoveTo(32,39);p.LineTo(83,17);p.LineTo(66,67);p.LineTo(55,49);p.LineTo(74,26);p.LineTo(50,44);p.Close();c.DrawPath(p,brush);
        for(int i=0;i<3;i++)c.DrawCircle(41-i*7,53+i*5,2-i*.35f,brush);
        c.DrawCircle(93,58,3,brush);c.DrawCircle(24,29,2,brush);c.Restore();
    }
}
