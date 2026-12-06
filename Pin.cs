using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

// A floating tool window that never takes focus, so typing stays on the pin.
class ToolWindow:Form {
    public ToolWindow(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;BackColor=Color.White;DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e){using(var p=new Pen(Color.FromArgb(214,219,226)))e.Graphics.DrawRectangle(p,0,0,ClientSize.Width-1,ClientSize.Height-1);}
    protected override bool ShowWithoutActivation{get{return true;}}
    protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80;return cp;}}
    protected override void WndProc(ref Message m){base.WndProc(ref m);if(m.Msg==0x21)m.Result=(IntPtr)3;}
}

// Desktop pin. A single click opens the toolbar and the image is edited in place.
class Pin:Form {
    Bitmap doc,canvas;double zx,zy;Point grab,initial,press;bool dragging,moved;int edge;Rectangle startBounds;
    readonly List<Picker.Mark> history=new List<Picker.Mark>();
    readonly Stack<Picker.Mark> future=new Stack<Picker.Mark>();
    readonly Dictionary<string,ToolStripButton> buttons=new Dictionary<string,ToolStripButton>();
    readonly Dictionary<int,ToolStripButton> sizes=new Dictionary<int,ToolStripButton>();
    readonly List<KeyValuePair<Color,ToolStripButton>> swatches=new List<KeyValuePair<Color,ToolStripButton>>();
    Picker.Mark pending;ToolWindow tools;ToolStripLabel percent;TextBox input;
    Rectangle textArea;Point anchor;bool sizingText;
    string tool="移动";Color ink=Color.FromArgb(240,55,68);int weight=3;
    static readonly Color Accent=Color.FromArgb(0,157,255);
    bool Editing{get{return tools!=null;}}
    Bitmap Current{get{return canvas??doc;}}
    Rectangle Whole{get{return new Rectangle(Point.Empty,doc.Size);}}
    public Pin(Bitmap b,Point pos){
        doc=b;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
        Text=L.T("桌面贴图");TopMost=true;ShowInTaskbar=false;DoubleBuffered=true;ResizeRedraw=true;KeyPreview=true;Cursor=Cursors.SizeAll;Font=Glyphs.UiFont(9f,FontStyle.Regular);
        var area=Screen.FromPoint(pos).WorkingArea;zx=zy=Math.Min(1,Math.Min((double)area.Width/b.Width,(double)area.Height/b.Height));ResizePin();
        Location=new Point(Math.Max(area.Left,Math.Min(pos.X,area.Right-Width)),Math.Max(area.Top,Math.Min(pos.Y,area.Bottom-Height)));
        var menu=new ContextMenuStrip{Font=Font};
        menu.Items.Add(L.T("编辑贴图"),null,delegate{BeginEdit();});
        menu.Items.Add(L.T("放大"),null,delegate{Zoom(1.25,Middle());});menu.Items.Add(L.T("缩小"),null,delegate{Zoom(1/1.25,Middle());});
        menu.Items.Add(L.T("加宽"),null,delegate{Stretch(zx*1.25,zy,Middle());});menu.Items.Add(L.T("变窄"),null,delegate{Stretch(zx/1.25,zy,Middle());});
        menu.Items.Add(L.T("加高"),null,delegate{Stretch(zx,zy*1.25,Middle());});menu.Items.Add(L.T("变矮"),null,delegate{Stretch(zx,zy/1.25,Middle());});
        menu.Items.Add(L.T("原始大小"),null,delegate{Stretch(1,1,Middle());});
        var top=new ToolStripMenuItem(L.T("置顶")){Checked=true,CheckOnClick=true};top.CheckedChanged+=delegate{TopMost=top.Checked;if(tools!=null)tools.TopMost=TopMost;};menu.Items.Add(top);
        menu.Items.Add(L.T("复制"),null,delegate{Copy();});menu.Items.Add(L.T("另存为…"),null,delegate{Save();});menu.Items.Add(L.T("关闭贴图"),null,delegate{Close();});ContextMenuStrip=menu;
        Move+=delegate{Place();};Resize+=delegate{Place();};
        FormClosed+=delegate{EndEdit();doc.Dispose();menu.Dispose();Font.Dispose();};
    }
    public void Replace(Bitmap b){EndEdit();doc.Dispose();doc=b;ResizePin();Invalidate();}
    void ResizePin(){Size=new Size(Math.Max(1,(int)Math.Round(doc.Width*zx)),Math.Max(1,(int)Math.Round(doc.Height*zy)));}
    Point Middle(){return new Point(ClientSize.Width/2,ClientSize.Height/2);}
    // Width and height scale separately: the wheel scales both, Shift+wheel or the left/right edges change
    // only the width, Alt+wheel or the top/bottom edges change only the height.
    void Zoom(double factor,Point at){Stretch(zx*factor,zy*factor,at);}
    // Scale around a point of the pin so the pixel under it stays still.
    void Stretch(double nx,double ny,Point at){
        CommitText();nx=ClampX(nx);ny=ClampY(ny);if(Math.Abs(nx-zx)<1e-6&&Math.Abs(ny-zy)<1e-6)return;
        double ix=at.X/zx,iy=at.Y/zy;var screen=PointToScreen(at);
        zx=nx;zy=ny;ResizePin();Location=new Point(screen.X-(int)Math.Round(ix*zx),screen.Y-(int)Math.Round(iy*zy));
        ShowPercent();Invalidate();
    }
    void ShowPercent(){if(percent!=null)percent.Text=Math.Abs(zx-zy)<0.005?Math.Round(zx*100)+"%":Math.Round(zx*100)+"×"+Math.Round(zy*100)+"%";}
    // Windows will not make a window larger than its max track size. Scaling past that would stretch the
    // image to a smaller window than expected and put marks in the wrong place, so each axis stops there.
    double ClampX(double z){double max=(double)SystemInformation.MaxWindowTrackSize.Width/doc.Width;return Math.Max(Math.Min(0.1,max),Math.Min(Math.Min(8,max),z));}
    double ClampY(double z){double max=(double)SystemInformation.MaxWindowTrackSize.Height/doc.Height;return Math.Max(Math.Min(0.1,max),Math.Min(Math.Min(8,max),z));}
    int EdgeAt(Point p){
        int k=Glyphs.Px(6),e=0;if(Width<k*4||Height<k*4)return 0;
        if(p.X<k)e|=1;else if(p.X>=Width-k)e|=2;
        if(p.Y<k)e|=4;else if(p.Y>=Height-k)e|=8;
        return e;
    }
    static Cursor EdgeCursor(int e){
        if(e==5||e==10)return Cursors.SizeNWSE;if(e==6||e==9)return Cursors.SizeNESW;
        return (e&3)!=0?Cursors.SizeWE:Cursors.SizeNS;
    }
    Cursor ToolCursor(){return !Editing||tool=="移动"?Cursors.SizeAll:tool=="文字"?Cursors.IBeam:Cursors.Cross;}
    // Drag an edge to stretch one direction; drag a corner to change both freely.
    void ResizeFromEdge(){
        Point m=MousePosition;int dx=m.X-grab.X,dy=m.Y-grab.Y;var r=startBounds;
        if((edge&3)!=0){
            int w=(edge&1)!=0?r.Width-dx:r.Width+dx;double nx=ClampX(Math.Max(16,w)/(double)doc.Width);
            int nw=Math.Max(1,(int)Math.Round(doc.Width*nx));zx=nx;r.X=(edge&1)!=0?startBounds.Right-nw:r.X;r.Width=nw;
        }
        if((edge&12)!=0){
            int h=(edge&4)!=0?r.Height-dy:r.Height+dy;double ny=ClampY(Math.Max(16,h)/(double)doc.Height);
            int nh=Math.Max(1,(int)Math.Round(doc.Height*ny));zy=ny;r.Y=(edge&4)!=0?startBounds.Bottom-nh:r.Y;r.Height=nh;
        }
        Bounds=r;ShowPercent();Invalidate();
    }
    Point Image(Point c){return new Point(Math.Max(0,Math.Min(doc.Width-1,(int)(c.X/zx))),Math.Max(0,Math.Min(doc.Height-1,(int)(c.Y/zy))));}

    void BeginEdit(){
        if(Editing)return;canvas=(Bitmap)doc.Clone();
        tools=new ToolWindow{TopMost=TopMost,Font=Font};
        var bar=Strip();var palette=Strip();
        foreach(string name in new[]{"移动","矩形","椭圆","箭头","直线","画笔","马赛克","遮盖","文字","编号"}){string n=name;Button(bar,n,n=="移动"?"移动选区":n,null,delegate{Choose(n);});}
        bar.Items.Add(new ToolStripSeparator());
        Button(bar,"撤销","撤销",null,delegate{Travel(false);});Button(bar,"重做","重做",null,delegate{Travel(true);});
        bar.Items.Add(new ToolStripSeparator());
        Button(bar,"复制","复制",null,Copy);Button(bar,"保存","保存",null,Save);Button(bar,"完成编辑","完成","完成",EndEdit);
        foreach(int width in new[]{2,3,6,10}){int n=width;sizes[n]=Small(palette,Glyphs.Dot(n),L.T("粗细")+" "+n+" px",delegate{weight=n;Restyle();});}
        palette.Items.Add(new ToolStripSeparator());
        string[] names={"红色","橙色","黄色","绿色","蓝色","紫色","黑色","白色"};
        Color[] colors={Color.FromArgb(240,55,68),Color.FromArgb(255,140,0),Color.FromArgb(255,200,0),Color.FromArgb(46,184,92),Accent,Color.FromArgb(140,90,220),Color.FromArgb(30,30,30),Color.White};
        for(int i=0;i<colors.Length;i++){Color c=colors[i];swatches.Add(new KeyValuePair<Color,ToolStripButton>(c,Small(palette,Glyphs.Swatch(c),names[i],delegate{ink=c;Restyle();})));}
        palette.Items.Add(new ToolStripSeparator());
        Small(palette,Glyphs.Make("缩小",Glyphs.Ink),"缩小",delegate{BarZoom(1/1.25);});
        percent=new ToolStripLabel(""){AutoSize=false,Width=Glyphs.Px(76),ToolTipText=L.T("点击恢复原始大小")};percent.Click+=delegate{holdTools=true;try{Stretch(1,1,Middle());}finally{holdTools=false;}};palette.Items.Add(percent);
        Small(palette,Glyphs.Make("放大",Glyphs.Ink),"放大",delegate{BarZoom(1.25);});
        tools.Controls.Add(bar);tools.Controls.Add(palette);bar.PerformLayout();palette.PerformLayout();
        EventHandler relayout=delegate{Arrange(bar,palette);};bar.SizeChanged+=relayout;palette.SizeChanged+=relayout;Arrange(bar,palette);
        Choose("矩形");Restyle();ShowPercent();Place();tools.Show(this);Arrange(bar,palette);Activate();Invalidate();
    }
    // Stack the two rows and size the window from their real sizes, which can change after the window is shown.
    void Arrange(ToolStrip bar,ToolStrip palette){
        if(tools==null)return;
        bar.Location=new Point(1,1);palette.Location=new Point(1,bar.Bottom);
        var size=new Size(Math.Max(bar.Width,palette.Width)+2,bar.Height+palette.Height+2);
        if(tools.ClientSize!=size){tools.ClientSize=size;Place();}
        tools.Invalidate();
    }
    ToolStrip Strip(){
        var s=new ClickStrip{NoActivate=true,Dock=DockStyle.None,GripStyle=ToolStripGripStyle.Hidden,BackColor=Color.White,Renderer=new FlatRenderer(),AutoSize=true,CanOverflow=false,ShowItemToolTips=true,Font=Font,
            Padding=new Padding(Glyphs.Px(4),Glyphs.Px(3),Glyphs.Px(4),Glyphs.Px(3))};
        return s;
    }
    void Button(ToolStrip strip,string title,string glyph,string text,Action action){
        var b=new ToolStripButton{ToolTipText=L.T(title),AutoToolTip=false,ImageScaling=ToolStripItemImageScaling.None,AutoSize=false};
        if(text==null){b.Image=Glyphs.Make(glyph,Glyphs.Ink);b.DisplayStyle=ToolStripItemDisplayStyle.Image;b.Size=new Size(Glyphs.Px(32),Glyphs.Px(32));}
        else {b.Image=Glyphs.Make(glyph,Glyphs.Accent);text=L.T(text);b.Text=text;b.ForeColor=Glyphs.Accent;b.Font=new Font(Font,FontStyle.Bold);b.DisplayStyle=ToolStripItemDisplayStyle.ImageAndText;
            b.Size=new Size(TextRenderer.MeasureText(text,b.Font).Width+Glyphs.Px(40),Glyphs.Px(32));}
        b.Click+=delegate{action();};strip.Items.Add(b);buttons[title]=b;
    }
    ToolStripButton Small(ToolStrip strip,Bitmap image,string title,Action action){
        var b=new ToolStripButton{Image=image,ToolTipText=L.T(title),AutoToolTip=false,ImageScaling=ToolStripItemImageScaling.None,DisplayStyle=ToolStripItemDisplayStyle.Image,AutoSize=false,Size=new Size(Glyphs.Px(28),Glyphs.Px(28))};
        b.Click+=delegate{action();};strip.Items.Add(b);return b;
    }
    void Choose(string name){CommitText();tool=name;foreach(var b in buttons)b.Value.Checked=b.Key==tool;Cursor=tool=="移动"?Cursors.SizeAll:tool=="文字"?Cursors.IBeam:Cursors.Cross;Sync();}
    void Restyle(){
        foreach(var pair in sizes)pair.Value.Checked=pair.Key==weight;
        foreach(var pair in swatches)pair.Value.Checked=pair.Key.ToArgb()==ink.ToArgb();
        if(input!=null){var f=input.Font;input.Font=ScreenFont();f.Dispose();input.ForeColor=ink;input.BackColor=Picker.Backdrop(ink);Fit();input.Focus();}
    }
    void Sync(){if(buttons.ContainsKey("撤销")){buttons["撤销"].Enabled=history.Count>0;buttons["重做"].Enabled=future.Count>0;}}
    bool holdTools;
    // Zooming from the toolbar keeps the toolbar still, so repeated clicks land on the same button.
    void BarZoom(double factor){holdTools=true;try{Zoom(factor,Middle());}finally{holdTools=false;}}
    void Place(){
        if(tools==null||holdTools)return;var area=Screen.FromControl(this).WorkingArea;int gap=Glyphs.Px(6);
        int x=Math.Max(area.Left,Math.Min(Right-tools.Width,area.Right-tools.Width));
        int y=Bottom+gap;if(y+tools.Height>area.Bottom)y=Top-tools.Height-gap;if(y<area.Top)y=Math.Max(area.Top,Math.Min(Bottom,area.Bottom)-tools.Height-gap);
        tools.Location=new Point(x,y);
    }
    void EndEdit(){
        if(!Editing)return;CommitText();
        if(history.Count>0){doc.Dispose();doc=canvas;}else canvas.Dispose();
        canvas=null;pending=null;foreach(var m in history)m.Dispose();history.Clear();ClearFuture();
        var t=tools;tools=null;percent=null;buttons.Clear();sizes.Clear();swatches.Clear();t.Close();t.Dispose();
        tool="移动";Cursor=Cursors.SizeAll;Invalidate();
    }
    void Add(Picker.Mark m){history.Add(m);ClearFuture();using(var g=Graphics.FromImage(canvas))m.Paint(g);Sync();Invalidate();}
    void ClearFuture(){foreach(var m in future)m.Dispose();future.Clear();}
    void Travel(bool forward){
        if(!Editing)return;CommitText();
        if(forward&&future.Count>0)history.Add(future.Pop());else if(!forward&&history.Count>0){int i=history.Count-1;future.Push(history[i]);history.RemoveAt(i);}
        using(var g=Graphics.FromImage(canvas)){g.Clear(Color.Transparent);g.DrawImageUnscaled(doc,0,0);foreach(var m in history)m.Paint(g);}Sync();Invalidate();
    }
    void Copy(){CommitText();Clipboard.SetImage(Current);}
    void Save(){CommitText();Desk.Save(Current);}

    Font ScreenFont(){return new Font("Microsoft YaHei UI",(float)Math.Max(6,(12+weight*2)*zx),GraphicsUnit.Pixel);}
    // Text: drag a box on the pin, then type in it. A plain click gives a default box.
    void StartText(Rectangle r){
        int px=12+weight*2;
        if(r.Width<20)r.Width=Math.Min(doc.Width,px*10);if(r.Height<px+8)r.Height=Math.Min(doc.Height,px*2);
        r.X=Math.Max(0,Math.Min(r.X,doc.Width-r.Width));r.Y=Math.Max(0,Math.Min(r.Y,doc.Height-r.Height));
        var font=ScreenFont();
        input=new TextBox{Multiline=true,AcceptsReturn=true,WordWrap=true,ScrollBars=ScrollBars.None,BorderStyle=BorderStyle.None,Font=font,ForeColor=ink,BackColor=Picker.Backdrop(ink),
            Bounds=new Rectangle((int)(r.X*zx),(int)(r.Y*zy),Math.Max(8,(int)(r.Width*zx)),Math.Max(font.Height,(int)(r.Height*zy)))};
        textArea=input.Bounds;input.TextChanged+=delegate{Fit();};
        Controls.Add(input);input.Focus();Invalidate();
    }
    void Fit(){
        if(input==null)return;
        int need=TextRenderer.MeasureText(input.Text+"W",input.Font,new Size(input.Width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl).Height;
        input.Height=Math.Max(textArea.Height,Math.Min(need,ClientSize.Height-input.Top));Invalidate();
    }
    void DropText(){if(input==null)return;var box=input;input=null;textArea=Rectangle.Empty;var f=box.Font;box.Dispose();f.Dispose();Focus();Invalidate();}
    void CommitText(){
        if(input==null)return;var b=input.Bounds;
        if(input.Text.Trim().Length>0){
            var m=new Picker.Mark("文字",ink,weight,Point.Empty,Whole);
            m.Area=new Rectangle((int)(b.X/zx),(int)(b.Y/zy),Math.Max(1,(int)(b.Width/zx)),Math.Max(1,(int)(b.Height/zy)));m.Text=input.Text;Add(m);
        }DropText();
    }

    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.InterpolationMode=Math.Min(zx,zy)>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(Current,ClientRectangle,new Rectangle(Point.Empty,doc.Size),GraphicsUnit.Pixel);
        g.PixelOffsetMode=PixelOffsetMode.Default;
        if(pending!=null){var state=g.Save();g.ScaleTransform((float)zx,(float)zy);pending.Paint(g);g.Restore(state);}
        if(!textArea.IsEmpty){var r=textArea;if(input!=null)r=input.Bounds;r.Inflate(3,3);using(var pen=new Pen(Accent,1.5f){DashStyle=DashStyle.Dash})g.DrawRectangle(pen,r);}
        if(Editing)using(var pen=new Pen(Accent,2))g.DrawRectangle(pen,1,1,ClientSize.Width-2,ClientSize.Height-2);
        else Outline(g);
    }
    // A dark outer line and a light inner line, so the pin's edge shows on light and dark backgrounds alike.
    // It is drawn on screen only: copying and saving use the image itself.
    void Outline(Graphics g){
        int w=ClientSize.Width,h=ClientSize.Height;if(w<4||h<4)return;
        using(var dark=new Pen(Color.FromArgb(70,70,70)))g.DrawRectangle(dark,0,0,w-1,h-1);
        using(var light=new Pen(Color.FromArgb(200,255,255,255)))g.DrawRectangle(light,1,1,w-3,h-3);
    }
    // The system drop shadow lifts the pin off whatever is behind it.
    protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ClassStyle|=0x20000;return cp;}}
    protected override void OnMouseDoubleClick(MouseEventArgs e){if(e.Button==MouseButtons.Left&&!Editing)BeginEdit();}
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        bool typing=input!=null;CommitText();press=MousePosition;moved=false;
        if((edge=EdgeAt(e.Location))!=0){grab=MousePosition;startBounds=Bounds;Capture=true;return;}
        if(!Editing||tool=="移动"){grab=MousePosition;initial=Location;dragging=true;Capture=true;return;}
        var p=Image(e.Location);
        if(tool=="文字"){if(typing)return;sizingText=true;anchor=p;textArea=Rectangle.Empty;Capture=true;return;}
        pending=new Picker.Mark(tool,ink,weight,p,Whole);pending.Number=1+history.Count(m=>m.Type=="编号");Capture=true;Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        if(Math.Abs(MousePosition.X-press.X)+Math.Abs(MousePosition.Y-press.Y)>3)moved=true;
        if(edge!=0&&Capture){ResizeFromEdge();return;}
        if(e.Button==MouseButtons.None&&!sizingText&&pending==null){int h=EdgeAt(e.Location);Cursor=h!=0?EdgeCursor(h):ToolCursor();}
        if(dragging&&Capture){Point p=MousePosition;Location=new Point(initial.X+p.X-grab.X,initial.Y+p.Y-grab.Y);return;}
        if(sizingText){var r=Desk.Box(anchor,Image(e.Location));textArea=new Rectangle((int)(r.X*zx),(int)(r.Y*zy),(int)((r.Width+1)*zx),(int)((r.Height+1)*zy));Invalidate();return;}
        if(pending!=null){pending.Update(Image(e.Location));Invalidate();}
    }
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        if(edge!=0){edge=0;Capture=false;return;}
        if(dragging){dragging=false;Capture=false;if(!moved&&!Editing)BeginEdit();return;}
        Capture=false;
        if(sizingText){sizingText=false;var r=Desk.Box(anchor,Image(e.Location));r.Width++;r.Height++;StartText(r);return;}
        if(pending!=null){pending.Update(Image(e.Location));if(!moved&&pending.Type!="编号"){pending.Dispose();pending=null;Invalidate();return;}if(pending.Type=="马赛克")pending.Pixelate(canvas);var m=pending;pending=null;Add(m);}
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        double f=Math.Pow(1.2,e.Delta/120.0);var mods=ModifierKeys;
        if((mods&Keys.Shift)!=0)Stretch(zx*f,zy,e.Location);else if((mods&Keys.Alt)!=0)Stretch(zx,zy*f,e.Location);else Zoom(f,e.Location);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(input!=null){if(key==Keys.Escape){DropText();return true;}if(key==Keys.Enter){CommitText();return true;}return base.ProcessCmdKey(ref msg,key);}
        switch(key){
            case Keys.Escape:if(Editing)EndEdit();else Close();return true;
            case Keys.Control|Keys.C:Copy();return true;
            case Keys.Control|Keys.S:Save();return true;
            case Keys.Control|Keys.Z:Travel(false);return true;
            case Keys.Control|Keys.Y:Travel(true);return true;
            case Keys.Control|Keys.Oemplus:case Keys.Control|Keys.Add:Zoom(1.25,Middle());return true;
            case Keys.Control|Keys.OemMinus:case Keys.Control|Keys.Subtract:Zoom(1/1.25,Middle());return true;
            case Keys.Control|Keys.D0:case Keys.Control|Keys.NumPad0:Stretch(1,1,Middle());return true;
        }return base.ProcessCmdKey(ref msg,key);
    }
}
