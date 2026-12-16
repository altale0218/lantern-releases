using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Runtime.Versioning;
using View=Android.Views.View;

namespace Lantern.AndroidApp;

// A sibling of the scroller, behind the actual toolbar. Only the two edge strips
// are sampled, and the controls and system icons never enter the blur pass.
internal sealed class FrostedEdge : View
{
    private readonly bool top;
    private readonly float density;
    private readonly Paint tint=new(PaintFlags.AntiAlias);
    private readonly Paint fade=new(PaintFlags.AntiAlias);
    private readonly PorterDuffXfermode blend=new(PorterDuff.Mode.DstIn!);
    private LinearGradient? mask;
    private Color background;
    private IBlurStrip? renderer;
    private bool fallback;
    internal View? Source;
    internal int Feather=>Math.Max(8,(int)(density*11));
    internal FrostedEdge(Context context,bool upper):base(context)
    {
        top=upper;
        density=Resources!.DisplayMetrics!.Density;
        ImportantForAccessibility=ImportantForAccessibility.No;
        fade.SetXfermode(blend);
    }
    internal void Style(Color color,bool dark)
    {
        background=color;
        tint.Color=Color.Argb(dark?191:182,color.R,color.G,color.B);
        Invalidate();
    }
    protected override void OnSizeChanged(int w,int h,int oldw,int oldh)
    {
        base.OnSizeChanged(w,h,oldw,oldh);
        if(h<=0||w<=0)return;
        fade.SetShader(null);mask?.Dispose();
        mask=new LinearGradient(0,top?h-Feather:Feather,0,top?h:0,Color.White,Color.Transparent,Shader.TileMode.Clamp!);
        fade.SetShader(mask);
    }
    protected override void OnDraw(Canvas canvas)
    {
        if(Width<=0||Height<=0||Source is not {} source||source.Visibility!=ViewStates.Visible)return;
        int x=source.Left-Left-source.ScrollX,y=source.Top-Top-source.ScrollY;
        int layer=canvas.SaveLayer(0,0,Width,Height,null);
        try
        {
            if(renderer==null)
                renderer=!fallback&&canvas.IsHardwareAccelerated&&OperatingSystem.IsAndroidVersionAtLeast(31)
                    ?new GpuStrip(12*density):new SampleStrip(density);
            renderer.Draw(canvas,source,Width,Height,x,y,background);
            canvas.DrawRect(0,0,Width,Height,tint);
        }
        catch(Exception error)when(error is Java.Lang.RuntimeException or ArgumentException or InvalidOperationException)
        {
            // Software canvases can reject hardware-only views. Retain a readable bar.
            renderer?.Dispose();renderer=null;fallback=true;
            canvas.DrawColor(background);
        }
        finally
        {
            canvas.DrawRect(0,0,Width,Height,fade);
            canvas.RestoreToCount(layer);
        }
    }
    internal void Release()
    {
        renderer?.Dispose();renderer=null;
    }
    protected override void OnDetachedFromWindow(){Release();base.OnDetachedFromWindow();}
    protected override void Dispose(bool disposing)
    {
        if(disposing){Release();tint.Dispose();fade.Dispose();blend.Dispose();mask?.Dispose();}
        base.Dispose(disposing);
    }
    private interface IBlurStrip:IDisposable
    {
        void Draw(Canvas canvas,View view,int w,int h,int x,int y,Color color);
    }
    [SupportedOSPlatform("android31.0")]
    private sealed class GpuStrip:IBlurStrip
    {
        private readonly RenderNode layer=new("Lantern navigation");
        private readonly RenderEffect effect;
        public GpuStrip(float radius)
        {
            effect=RenderEffect.CreateBlurEffect(radius,radius,Shader.TileMode.Clamp!);
            layer.SetRenderEffect(effect);
        }
        public void Draw(Canvas canvas,View view,int w,int h,int x,int y,Color color)
        {
            layer.SetPosition(0,0,w,h);
            var recording=layer.BeginRecording(w,h);
            try
            {
                recording.DrawColor(color);
                recording.Translate(x,y);
                view.Draw(recording);
            }
            finally{layer.EndRecording();}
            canvas.DrawRenderNode(layer);
        }
        public void Dispose(){layer.DiscardDisplayList();layer.Dispose();effect.Dispose();}
    }

    // Pre-Android 12: downsample only the visible edge, then apply a separable
    // binomial Gaussian kernel. Reuse both buffers between scroll events.
    private sealed class SampleStrip(float density):IBlurStrip
    {
        private readonly Paint paint=new(PaintFlags.FilterBitmap);
        private readonly Rect rect=new();
        private Bitmap? bitmap;
        private Canvas? buffer;
        private int[] pixels=[],temp=[];
        public void Draw(Canvas canvas,View view,int w,int h,int x,int y,Color color)
        {
            int scale=Math.Max(5,(int)(density*6));
            int width=Math.Max(1,w/scale),height=Math.Max(1,h/scale);
            if(bitmap?.Width!=width||bitmap.Height!=height)
            {
                buffer?.Dispose();bitmap?.Dispose();
                bitmap=Bitmap.CreateBitmap(width,height,Bitmap.Config.Argb8888!)!;
                buffer=new Canvas(bitmap);
                pixels=new int[width*height];temp=new int[pixels.Length];
            }
            bitmap.EraseColor(color);
            int mark=buffer!.Save();
            try{buffer.Scale(width/(float)w,height/(float)h);buffer.Translate(x,y);view.Draw(buffer);}
            finally{buffer.RestoreToCount(mark);}
            bitmap.GetPixels(pixels,0,width,0,0,width,height);
            for(int pass=0;pass<2;pass++)
            {
                Filter(pixels,temp,width,height,1,width);
                Filter(temp,pixels,height,width,width,1);
            }
            bitmap.SetPixels(pixels,0,width,0,0,width,height);
            rect.Set(0,0,w,h);canvas.DrawBitmap(bitmap,null,rect,paint);
        }
        private static void Filter(int[] input,int[] output,int length,int count,int step,int line)
        {
            for(int i=0;i<count;i++)
            for(int j=0;j<length;j++)
            {
                int r=0,g=0,b=0;
                for(int d=-2;d<=2;d++)
                {
                    int c=input[i*line+Math.Clamp(j+d,0,length-1)*step];
                    int weight=d==0?6:Math.Abs(d)==1?4:1;
                    r+=((c>>16)&255)*weight;g+=((c>>8)&255)*weight;b+=(c&255)*weight;
                }
                output[i*line+j]=unchecked((int)0xff000000)|((r>>4)<<16)|((g>>4)<<8)|(b>>4);
            }
        }
        public void Dispose(){buffer?.Dispose();bitmap?.Dispose();rect.Dispose();paint.Dispose();}
    }
}

internal sealed class EdgeLayout(Context context):FrameLayout(context)
{
    internal Func<bool>? FitContent;
    protected override void OnMeasure(int widthMeasureSpec,int heightMeasureSpec)
    {
        base.OnMeasure(widthMeasureSpec,heightMeasureSpec);
        if(FitContent?.Invoke()==true)base.OnMeasure(widthMeasureSpec,heightMeasureSpec);
    }
}
