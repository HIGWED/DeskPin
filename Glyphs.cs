using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class Glyphs {
    static float scale=-1;
    public static readonly Color Ink=Color.FromArgb(55,62,72);
    public static readonly Color Accent=Color.FromArgb(0,120,212);
    public static float Scale{get{if(scale<0){using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=Math.Max(1f,g.DpiX/96f);}return scale;}}
    public static int Px(float n){return (int)Math.Round(n*Scale);}
    public static Font UiFont(float size,FontStyle style){return new Font("Microsoft YaHei UI",size,style);}
    public static GraphicsPath Round(RectangleF r,float radius){
        var path=new GraphicsPath();float d=Math.Max(1f,Math.Min(radius*2,Math.Min(r.Width,r.Height)));
        path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    public static void FillRound(Graphics g,Rectangle r,float radius,Color color){
        var mode=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Round(r,radius))using(var b=new SolidBrush(color))g.FillPath(b,path);g.SmoothingMode=mode;
    }
    public static Bitmap Swatch(Color color){
        int n=Px(24);var image=new Bitmap(n,n);
        using(var g=Graphics.FromImage(image))using(var fill=new SolidBrush(color))using(var edge=new Pen(Color.FromArgb(70,0,0,0),1f)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(n/24f,n/24f);
            g.FillEllipse(fill,5,5,14,14);g.DrawEllipse(edge,5,5,14,14);
        }return image;
    }
    public static Bitmap Dot(int width){
        int n=Px(24);var image=new Bitmap(n,n);
        using(var g=Graphics.FromImage(image))using(var fill=new SolidBrush(Ink)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(n/24f,n/24f);
            float d=Math.Min(16f,3f+width*1.3f);g.FillEllipse(fill,12-d/2,12-d/2,d,d);
        }return image;
    }
    public static Bitmap Make(string name,Color color){
        int n=Px(24);var image=new Bitmap(n,n);using(var g=Graphics.FromImage(image))using(var p=new Pen(color,1.7f))using(var fill=new SolidBrush(color)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(n/24f,n/24f);p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            Action<int,int,int,int> line=(x,y,a,b)=>g.DrawLine(p,x,y,a,b);
            switch(name){
                case "移动选区":line(4,12,20,12);line(12,4,12,20);line(4,12,7,9);line(4,12,7,15);line(20,12,17,9);line(20,12,17,15);line(12,4,9,7);line(12,4,15,7);line(12,20,9,17);line(12,20,15,17);break;
                case "矩形":g.DrawRectangle(p,3,5,18,14);break;
                case "椭圆":g.DrawEllipse(p,3,5,18,14);break;
                case "箭头":line(4,19,19,5);line(12,5,19,5);line(19,5,19,12);break;
                case "直线":line(5,19,19,5);break;
                case "画笔":g.DrawPolygon(p,new[]{new Point(4,20),new Point(5,15),new Point(16,4),new Point(20,8),new Point(9,19)});line(14,6,18,10);break;
                case "马赛克":for(int y=0;y<3;y++)for(int x=0;x<3;x++){var r=new Rectangle(4+5*x,4+5*y,5,5);if((x+y)%2==0)g.FillRectangle(fill,r);else g.DrawRectangle(p,r);}break;
                case "遮盖":g.FillRectangle(fill,4,6,16,12);break;
                case "裁剪":line(7,3,7,17);line(7,17,21,17);line(3,7,17,7);line(17,7,17,21);break;
                case "文字":line(5,5,19,5);line(12,5,12,19);line(9,19,15,19);break;
                case "编号":g.DrawEllipse(p,3,3,18,18);line(10,10,13,8);line(13,8,13,16);break;
                case "更多":g.FillEllipse(fill,4,10.5f,3.4f,3.4f);g.FillEllipse(fill,10.3f,10.5f,3.4f,3.4f);g.FillEllipse(fill,16.6f,10.5f,3.4f,3.4f);break;
                case "重做":case "撤销":if(name=="重做"){g.TranslateTransform(24,0);g.ScaleTransform(-1,1);}g.DrawBezier(p,4,10,18,5,21,12,19,18);line(4,10,8,5);line(4,10,10,13);break;
                case "钉在桌面":g.DrawPolygon(p,new[]{new Point(10,4),new Point(19,9),new Point(16,10),new Point(14,15),new Point(15,18),new Point(5,12),new Point(9,12),new Point(12,7)});line(10,16,6,21);break;
                case "保存":line(12,3,12,15);line(8,11,12,15);line(12,15,16,11);line(4,16,4,20);line(4,20,20,20);line(20,20,20,16);break;
                case "复制":g.DrawRectangle(p,8,8,12,12);line(4,15,4,4);line(4,4,15,4);break;
                case "放大":case "缩小":g.DrawEllipse(p,4,4,12,12);line(15,15,20,20);line(7,10,13,10);if(name=="放大")line(10,7,10,13);break;
                case "取消":line(6,6,18,18);line(18,6,6,18);break;
                case "完成":line(5,12,10,17);line(10,17,19,7);break;
                case "窗口":g.DrawRectangle(p,3,5,18,14);line(3,9,21,9);break;
                case "桌面":g.DrawRectangle(p,3,4,18,12);line(12,16,12,20);line(8,20,16,20);break;
            }
        }return image;
    }
}

// Flat toolbar look: white background, rounded hover and checked highlights.
class FlatRenderer:ToolStripProfessionalRenderer {
    public FlatRenderer(){RoundedEdges=false;}
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
        if(e.ToolStrip is ToolStripDropDown){base.OnRenderToolStripBackground(e);return;}
        using(var b=new SolidBrush(e.ToolStrip.BackColor))e.Graphics.FillRectangle(b,e.AffectedBounds);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        if(e.ToolStrip is ToolStripDropDown){base.OnRenderToolStripBorder(e);return;}
        if(e.ToolStrip.Dock==DockStyle.Top)using(var p=new Pen(Color.FromArgb(228,231,235)))e.Graphics.DrawLine(p,0,e.ToolStrip.Height-1,e.ToolStrip.Width,e.ToolStrip.Height-1);
    }
    static void Back(Graphics g,ToolStripItem item,bool on){
        Color c;
        if(item.Pressed)c=Color.FromArgb(208,224,242);
        else if(on)c=Color.FromArgb(220,235,252);
        else if(item.Selected&&item.Enabled)c=Color.FromArgb(236,239,243);
        else return;
        Glyphs.FillRound(g,new Rectangle(1,1,item.Width-2,item.Height-2),Glyphs.Px(5),c);
    }
    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e){
        var b=e.Item as ToolStripButton;Back(e.Graphics,e.Item,b!=null&&b.Checked);
    }
    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e){Back(e.Graphics,e.Item,false);}
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
        if(e.ToolStrip is ToolStripDropDown){base.OnRenderSeparator(e);return;}
        var it=e.Item;using(var p=new Pen(Color.FromArgb(222,226,231))){
            if(e.Vertical){int x=it.Width/2;e.Graphics.DrawLine(p,x,Glyphs.Px(7),x,it.Height-Glyphs.Px(7));}
            else {int y=it.Height/2;e.Graphics.DrawLine(p,Glyphs.Px(4),y,it.Width-Glyphs.Px(4),y);}
        }
    }
}

// WinForms ToolStrip swallows the first click when its window is not active (MA_ACTIVATEANDEAT),
// so a tool needed several clicks. Let the click through; NoActivate also keeps focus where it was.
class ClickStrip:ToolStrip {
    public bool NoActivate;
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if(m.Msg==0x21)m.Result=(IntPtr)(NoActivate?3:1);
    }
}
