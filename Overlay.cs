using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

partial class Picker {
    readonly Bitmap frame, composed;
    readonly Rectangle desktop;
    readonly ToolStrip bar=new ClickStrip(),palette=new ClickStrip();
    readonly List<Mark> history=new List<Mark>();
    readonly Stack<Mark> future=new Stack<Mark>();
    readonly Dictionary<string,ToolStripButton> buttons=new Dictionary<string,ToolStripButton>();
    readonly Dictionary<int,ToolStripButton> sizes=new Dictionary<int,ToolStripButton>();
    readonly List<KeyValuePair<Color,ToolStripButton>> swatches=new List<KeyValuePair<Color,ToolStripButton>>();
    Rectangle selection,original,textArea,hintAt;
    Point anchor,pointer;
    string gesture="",tool="移动选区",hint;
    bool selected;
    int handle,weight=3;
    Color ink=Color.FromArgb(240,55,68);
    static readonly Color Accent=Color.FromArgb(0,157,255);
    static readonly Color LabelBack=Color.FromArgb(232,32,36,44);
    Mark pending;
    TextBox input;
    public Picker(Bitmap b,Rectangle bounds,int captureMode){
        frame=b;composed=(Bitmap)b.Clone();desktop=bounds;
        FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
        Bounds=bounds;TopMost=true;ShowInTaskbar=false;DoubleBuffered=true;KeyPreview=true;Cursor=Cursors.Cross;
        Font=Glyphs.UiFont(9f,FontStyle.Regular);
        ReadWindows(bounds);
        foreach(var strip in new[]{bar,palette}){
            strip.Dock=DockStyle.None;strip.GripStyle=ToolStripGripStyle.Hidden;strip.BackColor=Color.White;strip.Renderer=new FlatRenderer();
            strip.Padding=new Padding(Glyphs.Px(5),Glyphs.Px(4),Glyphs.Px(5),Glyphs.Px(4));strip.AutoSize=true;strip.CanOverflow=false;
            strip.ShowItemToolTips=false;strip.Font=Font;strip.Visible=false;Controls.Add(strip);
        }
        foreach(string name in new[]{"移动选区","矩形","椭圆","箭头","画笔","马赛克","文字","编号"}){string n=name;Button(bar,n,null,delegate{Choose(n);});}
        var more=new ToolStripDropDownButton{Image=Glyphs.Make("更多",Glyphs.Ink),ImageScaling=ToolStripItemImageScaling.None,DisplayStyle=ToolStripItemDisplayStyle.Image,ShowDropDownArrow=false,AutoSize=false,Size=ItemSize()};
        foreach(string name in new[]{"直线","遮盖"}){string n=name;more.DropDownItems.Add(L.T(n),Glyphs.Make(n,Glyphs.Ink),delegate{Choose(n);});}
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add(L.T("滚动长截图"),null,delegate{Live(false);});
        more.DropDownItems.Add(L.T("横向滚动截图"),null,delegate{Live(false,true);});
        more.DropDownItems.Add(L.T("录制 GIF"),null,delegate{Live(true);});
        more.DropDownItems.Add(L.T("提取文字 OCR"),null,delegate{Recognize();});
        more.DropDown.Font=Font;Hint(more,L.T("更多工具"));bar.Items.Add(more);
        bar.Items.Add(new ToolStripSeparator());
        Button(bar,"撤销",null,delegate{Travel(false);});Button(bar,"重做",null,delegate{Travel(true);});
        bar.Items.Add(new ToolStripSeparator());
        Button(bar,"钉在桌面",null,delegate{Finish("pin");});Button(bar,"保存",null,delegate{Finish("save");});
        Button(bar,"取消",null,Close);Button(bar,"完成 · 复制","完成",delegate{Finish("copy");});
        foreach(int width in new[]{2,3,6,10}){int n=width;sizes[n]=Swatch(Glyphs.Dot(n),L.T("粗细")+" "+n+" px",delegate{weight=n;Restyle();});}
        palette.Items.Add(new ToolStripSeparator());
        string[] names={"红色","橙色","黄色","绿色","蓝色","紫色","黑色","白色"};
        Color[] colors={Color.FromArgb(240,55,68),Color.FromArgb(255,140,0),Color.FromArgb(255,200,0),Color.FromArgb(46,184,92),Accent,Color.FromArgb(140,90,220),Color.FromArgb(30,30,30),Color.White};
        for(int i=0;i<colors.Length;i++){Color c=colors[i];swatches.Add(new KeyValuePair<Color,ToolStripButton>(c,Swatch(Glyphs.Swatch(c),names[i],delegate{ink=c;Restyle();})));}
        Restyle();
        Shown+=delegate{Bounds=desktop;Activate();pointer=PointToClient(MousePosition);
            if(captureMode==2){selection=new Rectangle(Point.Empty,frame.Size);LockSelection();}
            else Hover(pointer);};
        FormClosed+=delegate{composed.Dispose();foreach(var m in history)m.Dispose();foreach(var m in future)m.Dispose();};
    }
    static Size ItemSize(){return new Size(Glyphs.Px(34),Glyphs.Px(34));}
    ToolStripButton Button(ToolStrip strip,string title,string text,Action action){
        var b=new ToolStripButton{AutoToolTip=false,ImageScaling=ToolStripItemImageScaling.None};
        if(text==null){b.Image=Glyphs.Make(title,Glyphs.Ink);b.DisplayStyle=ToolStripItemDisplayStyle.Image;b.AutoSize=false;b.Size=ItemSize();}
        else {b.Image=Glyphs.Make("完成",Glyphs.Accent);text=L.T(text);b.Text=text;b.ForeColor=Glyphs.Accent;b.DisplayStyle=ToolStripItemDisplayStyle.ImageAndText;
            b.Font=new Font(Font,FontStyle.Bold);b.AutoSize=false;b.Size=new Size(TextRenderer.MeasureText(text,b.Font).Width+Glyphs.Px(42),Glyphs.Px(34));}
        b.Click+=delegate{action();};strip.Items.Add(b);buttons.Add(title,b);Hint(b,L.T(title));
        b.Disposed+=delegate{if(b.Image!=null)b.Image.Dispose();};
        return b;
    }
    ToolStripButton Swatch(Bitmap image,string title,Action action){
        var b=new ToolStripButton{AutoToolTip=false,Image=image,ImageScaling=ToolStripItemImageScaling.None,DisplayStyle=ToolStripItemDisplayStyle.Image,AutoSize=false,Size=new Size(Glyphs.Px(30),Glyphs.Px(30))};
        b.Click+=delegate{action();};palette.Items.Add(b);Hint(b,L.T(title));b.Disposed+=delegate{image.Dispose();};return b;
    }
    // Tooltips of a topmost full-screen form can be hidden behind it, so the overlay draws its own.
    void Hint(ToolStripItem item,string title){
        item.MouseEnter+=delegate{var old=HintBox();hint=title;var r=item.Bounds;r.Offset(item.Owner.Location);hintAt=r;Invalidate(old);Invalidate(HintBox());};
        item.MouseLeave+=delegate{if(hint==title){var old=HintBox();hint=null;Invalidate(old);}};
    }
    // Only the hint's own area is repainted; repainting the whole overlay is slow on large desktops.
    Rectangle HintBox(){
        if(hint==null||!bar.Visible)return Rectangle.Empty;
        var sz=TextRenderer.MeasureText(hint,Font);int w=sz.Width+Glyphs.Px(14),h=sz.Height+Glyphs.Px(8);
        int top=Math.Min(bar.Top,palette.Visible?palette.Top:bar.Top),bottom=Math.Max(bar.Bottom,palette.Visible?palette.Bottom:bar.Bottom);
        int y=top-h-Glyphs.Px(6);if(y<0)y=bottom+Glyphs.Px(6);
        var box=new Rectangle(Clamp(hintAt.Left+hintAt.Width/2-w/2,0,Math.Max(0,ClientSize.Width-w)),y,w,h);box.Inflate(2,2);return box;
    }
    void Restyle(){
        foreach(var pair in sizes)pair.Value.Checked=pair.Key==weight;
        foreach(var pair in swatches)pair.Value.Checked=pair.Key.ToArgb()==ink.ToArgb();
        if(input!=null){var f=input.Font;input.Font=TextFont(weight);f.Dispose();input.ForeColor=ink;input.BackColor=Backdrop(ink);Fit();input.Focus();}
        Invalidate();
    }
    internal static Font TextFont(int w){return new Font("Microsoft YaHei UI",12+w*2,GraphicsUnit.Pixel);}
    internal static Color Backdrop(Color c){return c.R*0.299+c.G*0.587+c.B*0.114>170?Color.FromArgb(58,62,70):Color.White;}
    void Choose(string name){CommitText();tool=name;foreach(var b in buttons)b.Value.Checked=b.Key==tool;ShowBars();Focus();Invalidate();}
    void Hover(Point p){selection=windows.Find(r=>r.Contains(p));if(selection.IsEmpty){selection=Screen.FromPoint(PointToScreen(p)).Bounds;selection.Offset(-desktop.X,-desktop.Y);}}
    static int Clamp(int n,int lo,int hi){return Math.Max(lo,Math.Min(n,hi));}
    Point Limit(Point p){return new Point(Clamp(p.X,0,frame.Width-1),Clamp(p.Y,0,frame.Height-1));}
    Point[] Handles(){int l=selection.Left,r=selection.Right-1,t=selection.Top,b=selection.Bottom-1,x=(l+r)/2,y=(t+b)/2;
        return new[]{new Point(l,t),new Point(x,t),new Point(r,t),new Point(r,y),new Point(r,b),new Point(x,b),new Point(l,b),new Point(l,y)};}
    int Hit(Point p){var hs=Handles();int k=Glyphs.Px(6);for(int i=0;i<hs.Length;i++)if(Math.Abs(p.X-hs[i].X)<=k&&Math.Abs(p.Y-hs[i].Y)<=k)return i;return -1;}
    void ShowBars(){
        bool on=selected&&gesture=="";hint=null;
        bar.Visible=on;palette.Visible=on&&tool!="移动选区";
        if(on){bar.PerformLayout();palette.PerformLayout();PositionBar();}
    }
    void PositionBar(){
        Rectangle screen=Screen.FromPoint(PointToScreen(new Point(selection.Right-1,selection.Bottom-1))).Bounds;
        screen.Offset(-desktop.X,-desktop.Y);int gap=Glyphs.Px(8);
        int x=Clamp(selection.Right-bar.Width,screen.Left,screen.Right-bar.Width);
        int y=selection.Bottom+gap;bool below=true;
        if(y+bar.Height>screen.Bottom){y=selection.Top-bar.Height-gap;below=false;}
        if(y<screen.Top){y=screen.Bottom-bar.Height-gap;below=false;}
        bar.Location=new Point(x,y);Round(bar);
        if(palette.Visible){
            int py=below?y+bar.Height+Glyphs.Px(6):y-palette.Height-Glyphs.Px(6);
            if(py<screen.Top||py+palette.Height>screen.Bottom)py=below?y-palette.Height-Glyphs.Px(6):y+bar.Height+Glyphs.Px(6);
            palette.Location=new Point(Clamp(x,screen.Left,screen.Right-palette.Width),py);Round(palette);
        }
    }
    static void Round(ToolStrip strip){var old=strip.Region;using(var path=Glyphs.Round(new RectangleF(0,0,strip.Width,strip.Height),Glyphs.Px(8)))strip.Region=new Region(path);if(old!=null)old.Dispose();}
    // A click that just misses the toolbars must not throw away the selection.
    bool NearBars(Point p){
        foreach(var s in new[]{bar,palette}){if(!s.Visible)continue;var r=s.Bounds;r.Inflate(Glyphs.Px(12),Glyphs.Px(12));if(r.Contains(p))return true;}
        return false;
    }
    void LockSelection(){selected=true;gesture="";ShowBars();Sync();Invalidate();}
    void Sync(){buttons["撤销"].Enabled=history.Count>0;buttons["重做"].Enabled=future.Count>0;buttons["移动选区"].Checked=tool=="移动选区";}
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button==MouseButtons.Right){if(input!=null){DropInput();return;}if(selected){ResetArea();return;}Close();return;}
        if(e.Button!=MouseButtons.Left)return;
        bool typing=input!=null;
        CommitText();pointer=anchor=Limit(e.Location);original=selection;
        if(!selected)gesture="select";
        else if((handle=Hit(pointer))>=0)gesture="resize";
        else if(!selection.Contains(pointer)){if(NearBars(pointer)||history.Count>0)return;ResetArea();Hover(pointer);original=selection;gesture="select";}
        else if(tool=="移动选区")gesture="move";
        else if(tool=="文字"){if(typing)return;gesture="text";textArea=new Rectangle(pointer,new Size(1,1));}
        else {gesture="draw";pending=new Mark(tool,ink,weight,pointer,selection);pending.Number=1+history.Count(m=>m.Type=="编号");}
        bar.Visible=palette.Visible=false;hint=null;Capture=true;Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        pointer=Limit(e.Location);
        if(gesture=="select"){if(Math.Abs(pointer.X-anchor.X)+Math.Abs(pointer.Y-anchor.Y)>3)selection=Inclusive(anchor,pointer);}
        else if(gesture=="move"){selection=original;selection.Offset(Clamp(pointer.X-anchor.X,-original.Left,frame.Width-original.Right),Clamp(pointer.Y-anchor.Y,-original.Top,frame.Height-original.Bottom));}
        else if(gesture=="resize"){
            var hs=HandlesFromOriginal();var fixedPoint=hs[(handle+4)%8];Point p=pointer;
            if(handle==1||handle==5)selection=Rectangle.FromLTRB(original.Left,Math.Min(p.Y,fixedPoint.Y),original.Right,Math.Max(p.Y,fixedPoint.Y)+1);
            else if(handle==3||handle==7)selection=Rectangle.FromLTRB(Math.Min(p.X,fixedPoint.X),original.Top,Math.Max(p.X,fixedPoint.X)+1,original.Bottom);
            else selection=Inclusive(fixedPoint,p);
        }else if(gesture=="text")textArea=Rectangle.Intersect(Inclusive(anchor,pointer),selection);
        else if(gesture=="draw")pending.Update(pointer);
        else if(!selected)Hover(pointer);
        if(selected&&gesture==""){int h=Hit(pointer);bool inside=selection.Contains(pointer);
            Cursor=h>=0?new[]{Cursors.SizeNWSE,Cursors.SizeNS,Cursors.SizeNESW,Cursors.SizeWE}[h%4]:inside&&tool=="移动选区"?Cursors.SizeAll:inside&&tool=="文字"?Cursors.IBeam:Cursors.Cross;}
        if(!selected||gesture!="")Invalidate();
    }
    Point[] HandlesFromOriginal(){var current=selection;selection=original;var result=Handles();selection=current;return result;}
    static Rectangle Inclusive(Point a,Point b){var r=Desk.Box(a,b);return new Rectangle(r.X,r.Y,r.Width+1,r.Height+1);}
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left||gesture=="")return;
        OnMouseMove(e);
        if(gesture=="text"){Capture=false;var area=textArea;LockSelection();StartText(area);return;}
        if(gesture=="draw"){if(pending.Type=="马赛克")pending.Pixelate(composed);Add(pending);pending=null;}
        Capture=false;LockSelection();
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e){if(selected&&e.Button==MouseButtons.Left&&tool=="移动选区"&&selection.Contains(e.Location))Finish("copy");}
    void ResetArea(){DropInput();foreach(var m in history)m.Dispose();history.Clear();ClearFuture();RefreshImage();selected=false;gesture="";Capture=false;bar.Hide();palette.Hide();tool="移动选区";foreach(var item in buttons.Values)item.Checked=false;Hover(pointer);Invalidate();}
    // Text goes into a box the user drags first. A plain click makes a default-sized box.
    void StartText(Rectangle area){
        var font=TextFont(weight);int pad=Glyphs.Px(4),line=font.Height;
        if(area.Width<Glyphs.Px(40))area.Width=Glyphs.Px(220);
        if(area.Height<line+pad*2)area.Height=line+pad*2;
        area.Width=Math.Min(area.Width,selection.Width);area.Height=Math.Min(area.Height,selection.Height);
        area.X=Clamp(area.X,selection.Left,selection.Right-area.Width);area.Y=Clamp(area.Y,selection.Top,selection.Bottom-area.Height);
        textArea=area;
        input=new TextBox{Multiline=true,AcceptsReturn=true,WordWrap=true,ScrollBars=ScrollBars.None,BorderStyle=BorderStyle.None,
            Font=font,ForeColor=ink,BackColor=Backdrop(ink),Bounds=new Rectangle(area.X+pad,area.Y+pad,Math.Max(8,area.Width-pad*2),Math.Max(line,area.Height-pad*2))};
        input.TextChanged+=delegate{Fit();};
        Controls.Add(input);input.BringToFront();input.Focus();Invalidate();
    }
    // Grow the box downward while typing so wrapped lines stay visible.
    void Fit(){
        if(input==null)return;int pad=Glyphs.Px(4);
        int need=TextRenderer.MeasureText(input.Text+"W",input.Font,new Size(input.Width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl).Height;
        int h=Math.Min(Math.Max(need,textArea.Height-pad*2),selection.Bottom-input.Top-pad);
        if(h>0&&h!=input.Height){input.Height=h;}
        textArea.Height=Math.Max(textArea.Height,input.Height+pad*2);Invalidate();
    }
    void DropInput(){if(input==null)return;var box=input;input=null;textArea=Rectangle.Empty;var f=box.Font;box.Dispose();f.Dispose();Focus();Invalidate();}
    void CommitText(){
        if(input==null)return;var box=input;
        if(box.Text.Trim().Length>0){var m=new Mark("文字",ink,weight,box.Location,selection);m.Area=box.Bounds;m.Text=box.Text;Add(m);}
        DropInput();
    }
    void Add(Mark m){history.Add(m);ClearFuture();using(var g=Graphics.FromImage(composed))m.Paint(g);Sync();Invalidate();}
    void ClearFuture(){foreach(var m in future)m.Dispose();future.Clear();}
    void RefreshImage(){using(var g=Graphics.FromImage(composed)){g.DrawImageUnscaled(frame,0,0);foreach(var m in history)m.Paint(g);}}
    void Travel(bool forward){CommitText();if(forward&&future.Count>0)history.Add(future.Pop());else if(!forward&&history.Count>0){int i=history.Count-1;future.Push(history[i]);history.RemoveAt(i);}RefreshImage();Sync();Invalidate();}
    Bitmap Result(){return composed.Clone(selection,PixelFormat.Format32bppArgb);}
    void Finish(string kind){
        if(!selected)return;CommitText();using(var b=Result()){
            if(kind=="copy")Clipboard.SetImage(b);else if(kind=="save"){if(!Desk.Save(b))return;}
            else new Pin((Bitmap)b.Clone(),PointToScreen(selection.Location)).Show();
        }Close();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(input!=null){if(key==Keys.Escape){DropInput();return true;}if(key==Keys.Enter){CommitText();return true;}return base.ProcessCmdKey(ref msg,key);}
        if(key==Keys.Escape){Close();return true;}if(!selected||gesture!="")return base.ProcessCmdKey(ref msg,key);
        switch(key){case Keys.Enter:case Keys.Control|Keys.C:Finish("copy");break;case Keys.Control|Keys.S:Finish("save");break;
            case Keys.Control|Keys.P:Finish("pin");break;case Keys.Control|Keys.Z:Travel(false);break;case Keys.Control|Keys.Y:Travel(true);break;
            case Keys.Left:case Keys.Right:case Keys.Up:case Keys.Down:
                selection.Offset(Clamp(key==Keys.Left?-1:key==Keys.Right?1:0,-selection.Left,frame.Width-selection.Right),Clamp(key==Keys.Up?-1:key==Keys.Down?1:0,-selection.Top,frame.Height-selection.Bottom));PositionBar();Invalidate();break;
            default:return base.ProcessCmdKey(ref msg,key);
        }return true;
    }
    void Shadow(Graphics g,Control c){
        if(!c.Visible)return;
        for(int i=1;i<=4;i++){var r=c.Bounds;r.Inflate(i,i);r.Offset(0,1);Glyphs.FillRound(g,r,Glyphs.Px(8)+i,Color.FromArgb(16,0,0,0));}
    }
    void Badge(Graphics g,string text,Rectangle box){
        Glyphs.FillRound(g,box,Glyphs.Px(4),LabelBack);
        TextRenderer.DrawText(g,text,Font,box,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.DrawImageUnscaled(frame,0,0);using(var dark=new SolidBrush(Color.FromArgb(100,0,0,0)))g.FillRectangle(dark,ClientRectangle);
        if(selection.Width>0&&selection.Height>0){
            g.DrawImage(composed,selection,selection,GraphicsUnit.Pixel);if(pending!=null)pending.Paint(g);
            using(var pen=new Pen(Accent,2))g.DrawRectangle(pen,selection.X,selection.Y,selection.Width-1,selection.Height-1);
            if(selected){int k=Glyphs.Px(4);foreach(var p in Handles()){var r=new Rectangle(p.X-k,p.Y-k,k*2,k*2);g.SmoothingMode=SmoothingMode.AntiAlias;g.FillEllipse(Brushes.White,r);using(var pen=new Pen(Accent,1.5f))g.DrawEllipse(pen,r);g.SmoothingMode=SmoothingMode.None;}}
            string size=selection.Width+" × "+selection.Height;var sz=TextRenderer.MeasureText(size,Font);
            int th=sz.Height+Glyphs.Px(6);Badge(g,size,new Rectangle(selection.Left,selection.Top-th-Glyphs.Px(4)<0?selection.Top+Glyphs.Px(4):selection.Top-th-Glyphs.Px(4),sz.Width+Glyphs.Px(12),th));
        }
        if(!textArea.IsEmpty&&(gesture=="text"||input!=null))using(var pen=new Pen(Accent,1.5f){DashStyle=DashStyle.Dash})g.DrawRectangle(pen,textArea.X,textArea.Y,textArea.Width-1,textArea.Height-1);
        Shadow(g,bar);Shadow(g,palette);
        if(hint!=null&&bar.Visible){var box=HintBox();box.Inflate(-2,-2);Badge(g,hint,box);}
        if(!selected||gesture=="resize"){
            var p=Limit(pointer);int lw=Glyphs.Px(120),lh=Glyphs.Px(80),ih=Glyphs.Px(24);
            int x=Clamp(p.X+20,0,frame.Width-lw-1),y=Clamp(p.Y+22,0,frame.Height-lh-ih-2);
            Rectangle lens=new Rectangle(x,y,lw,lh);g.FillRectangle(Brushes.Black,lens);
            g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(frame,lens,new Rectangle(p.X-9,p.Y-6,19,13),GraphicsUnit.Pixel);
            g.PixelOffsetMode=PixelOffsetMode.Default;
            using(var cross=new Pen(Color.FromArgb(160,0,157,255))){g.DrawLine(cross,x+lw/2,y,x+lw/2,y+lh-1);g.DrawLine(cross,x,y+lh/2,x+lw-1,y+lh/2);}
            g.DrawRectangle(Pens.White,x,y,lw-1,lh-1);
            var c=frame.GetPixel(p.X,p.Y);
            Badge(g,string.Format("#{0:X2}{1:X2}{2:X2}   {3}, {4}",c.R,c.G,c.B,p.X,p.Y),new Rectangle(x,y+lh+2,lw,ih));
        }
    }
    internal sealed class Mark:IDisposable {
        public readonly string Type;readonly Color color;readonly int width;readonly Rectangle clip;
        readonly List<Point> points=new List<Point>();Bitmap mosaic;
        public int Number;public string Text;public Rectangle Area;
        public Mark(string type,Color ink,int w,Point p,Rectangle r){Type=type;color=ink;width=w;clip=r;points.Add(p);points.Add(p);}
        public void Update(Point p){p=new Point(Clamp(p.X,clip.Left,clip.Right-1),Clamp(p.Y,clip.Top,clip.Bottom-1));if(Type=="画笔")points.Add(p);else points[1]=p;}
        public void Pixelate(Bitmap src){
            var r=Inclusive(points[0],points[1]);int block=width*4;
            mosaic=new Bitmap(Math.Max(1,(r.Width+block-1)/block),Math.Max(1,(r.Height+block-1)/block));
            using(var g=Graphics.FromImage(mosaic))g.DrawImage(src,new Rectangle(Point.Empty,mosaic.Size),r,GraphicsUnit.Pixel);
        }
        public void Paint(Graphics g){
            var state=g.Save();g.SetClip(clip,System.Drawing.Drawing2D.CombineMode.Intersect);var a=points[0];var end=points[points.Count-1];var r=Inclusive(a,end);
            using(var pen=new Pen(color,width))using(var brush=new SolidBrush(color)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                switch(Type){
                    case "画笔":pen.LineJoin=LineJoin.Round;g.DrawLines(pen,points.ToArray());g.FillEllipse(brush,a.X-width/2,a.Y-width/2,width,width);break;
                    case "矩形":g.DrawRectangle(pen,r.X,r.Y,r.Width-1,r.Height-1);break;
                    case "椭圆":g.DrawEllipse(pen,r);break;
                    case "箭头":using(var cap=new AdjustableArrowCap(4,5)){pen.CustomEndCap=cap;g.DrawLine(pen,a,end);}break;
                    case "直线":g.DrawLine(pen,a,end);break;
                    case "遮盖":g.FillRectangle(brush,r);break;
                    case "文字":g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        using(var f=TextFont(width))g.DrawString(Text,f,brush,new RectangleF(Area.X,Area.Y,Area.Width+2,Math.Max(Area.Height,clip.Bottom-Area.Y)));break;
                    case "编号":int d=22+width*2;var circle=new Rectangle(a.X-d/2,a.Y-d/2,d,d);g.FillEllipse(brush,circle);
                        using(var f=new Font("Segoe UI",d*0.55f,FontStyle.Bold,GraphicsUnit.Pixel))using(var sf=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})g.DrawString(Number.ToString(),f,color.GetBrightness()>0.7f?Brushes.Black:Brushes.White,circle,sf);break;
                    case "马赛克":if(mosaic==null){pen.DashStyle=DashStyle.Dot;g.DrawRectangle(pen,r);}else {g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(mosaic,r,new Rectangle(Point.Empty,mosaic.Size),GraphicsUnit.Pixel);}break;
                }
            }g.Restore(state);
        }
        public void Dispose(){if(mosaic!=null)mosaic.Dispose();}
    }
}
