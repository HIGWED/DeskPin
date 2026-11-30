using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.IO;

static class Desk {
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [STAThread] static void Main() {
        try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }
        catch(EntryPointNotFoundException) { SetProcessDPIAware(); }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { MessageBox.Show(e.Exception.Message,L.T("截图贴图")); };
        L.Load();
        Application.Run(new Home());
    }
    public static Rectangle Box(Point a, Point b) { return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)); }
    public static bool Save(Bitmap b) {
        using(var d=new SaveFileDialog { Filter=L.T("PNG 图片|*.png|JPEG 图片|*.jpg"),FileName=L.T("截图_")+DateTime.Now.ToString("yyyyMMdd_HHmmss"),AddExtension=true }) {
            if(d.ShowDialog()!=DialogResult.OK)return false;
            b.Save(d.FileName,d.FilterIndex==2?ImageFormat.Jpeg:ImageFormat.Png);return true;
        }
    }
    public static void Edit(Bitmap b,Point pos) { new Editor(b,pos).Show(); }
}

class Home:Form {
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h,int id);
    readonly NotifyIcon tray=new NotifyIcon();
    readonly Label help=new Label(),langLabel=new Label();
    readonly ComboBox lang=new ComboBox();
    readonly string[] names={"区域截图","窗口截图","整个桌面"};
    readonly List<Button> shots=new List<Button>();
    readonly List<ToolStripMenuItem> shotItems=new List<ToolStripMenuItem>();
    ToolStripMenuItem openItem,exitItem,langItem,zhItem,jaItem;
    int hotkey;bool busy;
    public Home() {
        StartPosition=FormStartPosition.CenterScreen; AutoScaleMode=AutoScaleMode.None;
        // Sizes are written for 100% scaling and multiplied by the screen scale (125%, 150%...) here,
        // so the layout grows together with the point-sized font instead of the text outgrowing the window.
        ClientSize=new Size(Glyphs.Px(430),Glyphs.Px(190)); FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
        Font=Glyphs.UiFont(9f,FontStyle.Regular);BackColor=Color.White;
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Glyphs.Px(68),Padding=new Padding(Glyphs.Px(12),Glyphs.Px(14),Glyphs.Px(12),Glyphs.Px(4))};
        string[] icons={"矩形","窗口","桌面"};
        var menu=new ContextMenuStrip();
        for(int i=0;i<3;i++) {
            int mode=i;
            bool main=i==0;
            var btn=new Button{Width=Glyphs.Px(123),Height=Glyphs.Px(40),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
                Image=Glyphs.Make(icons[i],main?Color.White:Glyphs.Ink),TextImageRelation=TextImageRelation.ImageBeforeText,
                BackColor=main?Glyphs.Accent:Color.FromArgb(244,246,249),ForeColor=main?Color.White:Glyphs.Ink,Margin=new Padding(0,0,Glyphs.Px(10),0)};
            btn.FlatAppearance.BorderColor=main?Glyphs.Accent:Color.FromArgb(214,219,226);
            btn.FlatAppearance.MouseOverBackColor=main?Color.FromArgb(16,132,224):Color.FromArgb(232,238,246);
            btn.Click+=delegate{Shot(mode);}; bar.Controls.Add(btn);shots.Add(btn);
            var item=new ToolStripMenuItem("",null,delegate{Shot(mode);});menu.Items.Add(item);shotItems.Add(item);
        }
        langItem=new ToolStripMenuItem();
        zhItem=new ToolStripMenuItem("中文",null,delegate{ChangeLanguage(false);});
        jaItem=new ToolStripMenuItem("日本語",null,delegate{ChangeLanguage(true);});
        langItem.DropDownItems.Add(zhItem);langItem.DropDownItems.Add(jaItem);
        openItem=new ToolStripMenuItem("",null,delegate{Reveal();});
        exitItem=new ToolStripMenuItem("",null,delegate{Close();});
        menu.Items.Add(new ToolStripSeparator());menu.Items.Add(langItem);menu.Items.Add(openItem);menu.Items.Add(exitItem);
        tray.Icon=SystemIcons.Application; tray.ContextMenuStrip=menu; tray.Visible=true;
        tray.DoubleClick+=delegate{Reveal();};
        var bottom=new Panel{Dock=DockStyle.Bottom,Height=Glyphs.Px(40),Padding=new Padding(Glyphs.Px(12),Glyphs.Px(4),Glyphs.Px(12),Glyphs.Px(8))};
        lang.DropDownStyle=ComboBoxStyle.DropDownList;lang.Items.AddRange(new object[]{"中文","日本語"});lang.Width=Glyphs.Px(110);lang.Dock=DockStyle.Right;
        lang.SelectedIndex=L.Ja?1:0;lang.SelectedIndexChanged+=delegate{ChangeLanguage(lang.SelectedIndex==1);};
        langLabel.Dock=DockStyle.Right;langLabel.AutoSize=false;langLabel.Width=Glyphs.Px(80);langLabel.TextAlign=ContentAlignment.MiddleRight;langLabel.ForeColor=Color.FromArgb(100,106,116);
        bottom.Controls.Add(langLabel);bottom.Controls.Add(lang);
        help.Dock=DockStyle.Fill; help.Padding=new Padding(Glyphs.Px(14),Glyphs.Px(6),Glyphs.Px(8),Glyphs.Px(4)); help.ForeColor=Color.FromArgb(100,106,116); Controls.Add(help); Controls.Add(bottom); Controls.Add(bar);
        Resize+=delegate{if(WindowState==FormWindowState.Minimized) Hide();};
        Shown+=delegate {
            bool ok=RegisterHotKey(Handle,17,0x4003,(uint)Keys.A);
            bool fallback=!ok&&RegisterHotKey(Handle,17,0x4003,(uint)Keys.Q);
            hotkey=ok?0:fallback?1:2;ApplyTexts();
        };
        ApplyTexts();
        FormClosed+=delegate{UnregisterHotKey(Handle,17);tray.Dispose();};
    }
    void ChangeLanguage(bool ja){if(L.Ja==ja&&lang.SelectedIndex==(ja?1:0))return;L.Set(ja);if(lang.SelectedIndex!=(ja?1:0))lang.SelectedIndex=ja?1:0;ApplyTexts();}
    // New screenshot and pin windows read the language when they open; this window updates in place.
    void ApplyTexts(){
        Text=L.T("截图贴图");tray.Text=Text;
        for(int i=0;i<3;i++){shots[i].Text=" "+L.T(names[i]);shotItems[i].Text=L.T(names[i]);}
        langItem.Text=L.T("语言")+" / Language";zhItem.Checked=!L.Ja;jaItem.Checked=L.Ja;
        openItem.Text=L.T("打开控制台");exitItem.Text=L.T("退出");langLabel.Text=L.T("语言")+"：";
        help.Text=L.T(hotkey==0?"Ctrl + Alt + A   截图":hotkey==1?"Ctrl + Alt + A 已被占用，改用 Ctrl + Alt + Q":"快捷键已被占用，请用按钮或托盘菜单截图")+"\n"+L.T("最小化后在托盘运行。关闭此窗口将退出并关闭贴图。");
    }
    void Reveal(){Show();WindowState=FormWindowState.Normal;Activate();}
    protected override void WndProc(ref Message m){if(m.Msg==0x312 && m.WParam.ToInt32()==17) Shot(0);base.WndProc(ref m);}
    async void Shot(int mode){
        if(busy)return; busy=true; bool visible=Visible;
        try {
            Hide(); await System.Threading.Tasks.Task.Delay(230); if(IsDisposed)return;
            var bounds=SystemInformation.VirtualScreen;
            using(var frame=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(frame)) g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
                using(var pick=new Picker(frame,bounds,mode)) pick.ShowDialog();
            }
        } catch(System.ComponentModel.Win32Exception ex){MessageBox.Show(L.T("无法读取当前桌面。请在已解锁的交互式 Windows 桌面重试。")+Environment.NewLine+ex.Message,L.T("截图失败"));} finally {busy=false;if(visible&&!Visible&&!IsDisposed)Reveal();}
    }
}

partial class Picker:Form {
    [StructLayout(LayoutKind.Sequential)] struct Rect{public int L,T,R,B;}
    delegate bool Visit(IntPtr h,IntPtr data);
    [DllImport("user32")]static extern bool EnumWindows(Visit visit,IntPtr data);
    [DllImport("user32")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32")]static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("dwmapi",EntryPoint="DwmGetWindowAttribute")]static extern int FrameRect(IntPtr h,int attr,out Rect r,int size);
    [DllImport("dwmapi",EntryPoint="DwmGetWindowAttribute")]static extern int Cloaked(IntPtr h,int attr,out int flag,int size);
    readonly List<Rectangle> windows=new List<Rectangle>();
    void ReadWindows(Rectangle bounds){
        EnumWindows(delegate(IntPtr h,IntPtr unused){
            int flag;Rect r;
            if(IsWindowVisible(h)&&!IsIconic(h)&&(Cloaked(h,14,out flag,4)!=0||flag==0)&&(FrameRect(h,9,out r,16)==0||GetWindowRect(h,out r))){
                var box=Rectangle.Intersect(bounds,Rectangle.FromLTRB(r.L,r.T,r.R,r.B));box.Offset(-bounds.X,-bounds.Y);
                if(box.Width>1&&box.Height>1)windows.Add(box);
            }return true;
        },IntPtr.Zero);
    }
}

class Surface:Panel {public Surface(){DoubleBuffered=true;ResizeRedraw=true;}}
class Editor:Form {
    Bitmap doc;
    readonly List<Bitmap> undo=new List<Bitmap>(),redo=new List<Bitmap>();
    readonly Surface canvas=new Surface();
    readonly ToolStrip strip=new ToolStrip();
    readonly ToolStrip actions=new ToolStrip();
    readonly ToolStripStatusLabel info=new ToolStripStatusLabel();
    readonly List<ToolStripButton> modes=new List<ToolStripButton>();
    readonly List<Point> stroke=new List<Point>();
    readonly Point origin; readonly Pin existing;
    string mode;Color ink=Color.Crimson;int weight=4;bool drawing;
    TextBox input;ToolStripButton swatch;Rectangle textDoc;Font textFont;
    public Editor(Bitmap b,Point pos,Pin pin=null){
        doc=b;origin=pos;existing=pin;Text=L.T("截图编辑");KeyPreview=true;StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;Size=new Size(Math.Min(Glyphs.Px(1040),Screen.FromPoint(pos).WorkingArea.Width),Math.Min(Glyphs.Px(720),Screen.FromPoint(pos).WorkingArea.Height));MinimumSize=new Size(Glyphs.Px(420),Glyphs.Px(250));
        var status=new StatusStrip();status.Items.Add(info);
        Font=Glyphs.UiFont(9f,FontStyle.Regular);
        canvas.Dock=DockStyle.Fill;canvas.BackColor=Color.FromArgb(36,40,47);canvas.Cursor=Cursors.Cross;
        strip.GripStyle=actions.GripStyle=ToolStripGripStyle.Hidden;
        foreach(var s in new[]{strip,actions}){s.Renderer=new FlatRenderer();s.BackColor=Color.White;s.Padding=new Padding(Glyphs.Px(6),Glyphs.Px(3),Glyphs.Px(6),Glyphs.Px(3));s.ImageScalingSize=new Size(Glyphs.Px(24),Glyphs.Px(24));}
        status.BackColor=Color.FromArgb(246,247,249);
        foreach(string name in new[]{"画笔","直线","箭头","矩形","椭圆","文字","马赛克","遮盖","裁剪"}){
            string n=name; modes.Add(Add(strip,n,delegate{SelectTool(n);}));
        }
        strip.Items.Add(new ToolStripSeparator());
        swatch=Add(strip,"颜色",delegate{using(var d=new ColorDialog{Color=ink,FullOpen=true})if(d.ShowDialog()==DialogResult.OK){ink=d.Color;Paintbox();}});swatch.ToolTipText=L.T("选择画笔、文字和遮盖颜色");Paintbox();
        var widths=new ToolStripComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AutoSize=false,Width=Glyphs.Px(56)};
        widths.Items.AddRange(new object[]{"2 px","4 px","8 px","16 px"});widths.SelectedIndex=1;widths.SelectedIndexChanged+=delegate{weight=2<<widths.SelectedIndex;};strip.Items.Add(widths);
        Add(actions,"撤销",delegate{Travel(undo,redo);});Add(actions,"重做",delegate{Travel(redo,undo);});
        actions.Items.Add(new ToolStripSeparator());
        Add(actions,"复制",Copy);Add(actions,"保存…",delegate{CommitText();Desk.Save(doc);});Add(actions,pin==null?"贴到桌面":"更新贴图",Stick);
        Controls.Add(canvas);Controls.Add(status);Controls.Add(strip);Controls.Add(actions);
        canvas.Paint+=PaintCanvas;canvas.MouseDown+=Begin;canvas.MouseMove+=MovePen;canvas.MouseUp+=End;
        canvas.Resize+=delegate{PlaceText();};
        canvas.MouseCaptureChanged+=delegate{if(!canvas.Capture&&drawing){drawing=false;canvas.Invalidate();}};
        SelectTool("箭头");
        FormClosed+=delegate{doc.Dispose();Clear(undo);Clear(redo);};
    }
    static ToolStripButton Add(ToolStrip bar,string name,Action act){
        string glyph=name.TrimEnd('…');if(glyph=="贴到桌面"||glyph=="更新贴图")glyph="钉在桌面";
        var b=new ToolStripButton(L.T(name)){Tag=name,Image=Glyphs.Make(glyph,Glyphs.Ink),ImageScaling=ToolStripItemImageScaling.None,DisplayStyle=ToolStripItemDisplayStyle.ImageAndText,Padding=new Padding(Glyphs.Px(2),Glyphs.Px(2),Glyphs.Px(4),Glyphs.Px(2))};
        b.Click+=delegate{act();};bar.Items.Add(b);return b;}
    void Paintbox(){var old=swatch.Image;swatch.Image=Glyphs.Swatch(ink);if(old!=null)old.Dispose();if(input!=null){input.ForeColor=ink;input.BackColor=Backdrop(ink);input.Focus();}}
    static Color Backdrop(Color c){return c.R*0.299+c.G*0.587+c.B*0.114>170?Color.FromArgb(58,62,70):Color.White;}
    int FontPx(){return 12+weight*2;}
    // Text tool: drag a box on the image, then type inside it.
    // The text box remembers its place on the image, so resizing the window only moves it.
    void StartText(Rectangle r){
        int px=FontPx();
        if(r.Width<40)r.Width=Math.Max(r.Width,Math.Min(doc.Width,px*10));
        if(r.Height<px+8)r.Height=Math.Min(doc.Height,px*2);
        r.X=Math.Max(0,Math.Min(r.X,doc.Width-r.Width));r.Y=Math.Max(0,Math.Min(r.Y,doc.Height-r.Height));
        textDoc=r;
        input=new TextBox{Multiline=true,AcceptsReturn=true,WordWrap=true,ScrollBars=ScrollBars.None,BorderStyle=BorderStyle.None,ForeColor=ink,BackColor=Backdrop(ink)};
        input.TextChanged+=delegate{FitText();};
        canvas.Controls.Add(input);PlaceText();input.Focus();
    }
    void PlaceText(){
        if(input==null)return;var v=View();double k=(double)v.Width/doc.Width;
        var old=textFont;var font=new Font("Microsoft YaHei UI",(float)Math.Max(6,FontPx()*k),GraphicsUnit.Pixel);input.Font=textFont=font;
        if(old!=null)old.Dispose();
        input.Bounds=new Rectangle(v.X+(int)(textDoc.X*k),v.Y+(int)(textDoc.Y*k),Math.Max(8,(int)(textDoc.Width*k)),Math.Max(font.Height,(int)(textDoc.Height*k)));
        FitText();
    }
    void FitText(){
        var box=input;if(box==null)return;var v=View();double k=(double)v.Width/doc.Width;
        int min=Math.Max(box.Font.Height,(int)(textDoc.Height*k));
        int need=TextRenderer.MeasureText(box.Text+"W",box.Font,new Size(box.Width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl).Height;
        box.Height=Math.Min(Math.Max(min,need),Math.Max(min,v.Bottom-box.Top));canvas.Invalidate();
    }
    void DropText(){if(input==null)return;var box=input;input=null;var f=textFont;textFont=null;box.Dispose();if(f!=null)f.Dispose();canvas.Focus();canvas.Invalidate();}
    void CommitText(){
        if(input==null)return;
        if(input.Text.Trim().Length>0){
            var area=new RectangleF(textDoc.X,textDoc.Y,textDoc.Width+2,doc.Height-textDoc.Y);
            Snapshot();using(var g=Graphics.FromImage(doc))using(var brush=new SolidBrush(ink))using(var font=new Font("Microsoft YaHei UI",FontPx(),GraphicsUnit.Pixel)){
                g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;g.DrawString(input.Text,font,brush,area);}
        }
        DropText();
    }
    void SelectTool(string n){CommitText();mode=n;foreach(var b in modes)b.Checked=(string)b.Tag==n;RefreshInfo();}
    void RefreshInfo(){info.Text=doc.Width+" × "+doc.Height+" px     "+L.T(mode)+"  ·  "+L.T(mode=="文字"?"拖出文字框后输入，Enter 写入，Shift+Enter 换行":"按住左键拖动")+"     Ctrl+Z "+L.T("撤销");}
    Rectangle View(){float k=Math.Min((float)Math.Max(1,canvas.Width-16)/doc.Width,(float)Math.Max(1,canvas.Height-16)/doc.Height);k=Math.Min(1,k);int w=Math.Max(1,(int)(doc.Width*k)),h=Math.Max(1,(int)(doc.Height*k));return new Rectangle((canvas.Width-w)/2,(canvas.Height-h)/2,w,h);}
    Point Pixel(Point p){var r=View();return new Point(Math.Max(0,Math.Min(doc.Width-1,(int)((p.X-r.X)*(double)doc.Width/r.Width))),Math.Max(0,Math.Min(doc.Height-1,(int)((p.Y-r.Y)*(double)doc.Height/r.Height))));}
    void PaintCanvas(object sender,PaintEventArgs e){
        var r=View();var g=e.Graphics;g.TranslateTransform(r.X,r.Y);g.ScaleTransform((float)r.Width/doc.Width,(float)r.Height/doc.Height);
        g.DrawImage(doc,new Rectangle(Point.Empty,doc.Size));g.SetClip(new Rectangle(Point.Empty,doc.Size));
        if(drawing)Render(g,true);
        if(input!=null){g.ResetTransform();g.ResetClip();var b=input.Bounds;b.Inflate(3,3);using(var pen=new Pen(Color.DeepSkyBlue,1.5f){DashStyle=DashStyle.Dash})g.DrawRectangle(pen,b);}
    }
    void Begin(object sender,MouseEventArgs e){
        if(e.Button!=MouseButtons.Left||!View().Contains(e.Location))return;Point p=Pixel(e.Location);
        if(input!=null){CommitText();if(mode=="文字")return;}
        stroke.Clear();stroke.Add(p);stroke.Add(p);drawing=true;canvas.Capture=true;canvas.Invalidate();
    }
    void MovePen(object sender,MouseEventArgs e){if(!drawing)return;Point p=Pixel(e.Location);if(mode=="画笔")stroke.Add(p);else stroke[1]=p;canvas.Invalidate();}
    Rectangle Mark(){Point a=stroke[0],b=stroke[stroke.Count-1];var r=Desk.Box(a,b);r.Width++;r.Height++;return r;}
    void End(object sender,MouseEventArgs e){
        if(!drawing||e.Button!=MouseButtons.Left)return;MovePen(sender,e);drawing=false;canvas.Capture=false;
        var r=Mark(); if(mode=="文字"){canvas.Invalidate();StartText(r);return;}
        if(mode=="裁剪"){if(r.Width>1&&r.Height>1){var cut=doc.Clone(r,PixelFormat.Format32bppArgb);Snapshot();doc.Dispose();doc=cut;}}
        else {Snapshot();using(var g=Graphics.FromImage(doc))Render(g,false);}
        RefreshInfo();canvas.Invalidate();
    }
    void Render(Graphics g,bool preview){
        var a=stroke[0];var b=stroke[stroke.Count-1];var r=Mark();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(ink,weight))using(var brush=new SolidBrush(ink)){
            if(mode=="画笔"){pen.LineJoin=LineJoin.Round;g.DrawLines(pen,stroke.ToArray());g.FillEllipse(brush,a.X-weight/2,a.Y-weight/2,weight,weight);}
            else if(mode=="矩形")g.DrawRectangle(pen,r.X,r.Y,r.Width-1,r.Height-1);
            else if(mode=="椭圆")g.DrawEllipse(pen,r);
            else if(mode=="直线"||mode=="箭头"){if(mode=="箭头")pen.EndCap=LineCap.ArrowAnchor;g.DrawLine(pen,a,b);}
            else if(mode=="遮盖")g.FillRectangle(brush,r);
            else if(mode=="马赛克"&&!preview){
                int step=Math.Max(8,weight*4);
                Bitmap source=undo[undo.Count-1];
                for(int y=r.Top;y<r.Bottom;y+=step)for(int x=r.Left;x<r.Right;x+=step){
                    int w=Math.Min(step,r.Right-x),h=Math.Min(step,r.Bottom-y);
                    brush.Color=source.GetPixel(x+w/2,y+h/2);g.FillRectangle(brush,x,y,w,h);
                }
            } else {pen.Color=Color.DeepSkyBlue;pen.Width=2;pen.DashStyle=DashStyle.Dash;g.DrawRectangle(pen,r);}
        }
    }
    static void Clear(List<Bitmap> list){foreach(var b in list)b.Dispose();list.Clear();}
    void Snapshot(){Clear(redo);undo.Add((Bitmap)doc.Clone());long size=0;foreach(var b in undo)size+=4L*b.Width*b.Height;
        while(undo.Count>1&&(undo.Count>30||size>160L*1024*1024)){var b=undo[0];size-=4L*b.Width*b.Height;b.Dispose();undo.RemoveAt(0);}}
    void Travel(List<Bitmap> from,List<Bitmap> to){CommitText();if(drawing||from.Count==0)return;to.Add(doc);doc=from[from.Count-1];from.RemoveAt(from.Count-1);RefreshInfo();canvas.Invalidate();}
    void Copy(){CommitText();Clipboard.SetImage(doc);info.Text=L.T("已复制图片");}
    void Stick(){CommitText();var b=(Bitmap)doc.Clone();if(existing!=null&&!existing.IsDisposed)existing.Replace(b);else new Pin(b,origin).Show();Close();}
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(input!=null){if(key==Keys.Escape){DropText();return true;}if(key==Keys.Enter){CommitText();return true;}return base.ProcessCmdKey(ref msg,key);}
        switch(key){
            case Keys.Control|Keys.Z:Travel(undo,redo);return true;
            case Keys.Control|Keys.Y:Travel(redo,undo);return true;
            case Keys.Control|Keys.C:Copy();return true;
            case Keys.Control|Keys.S:Desk.Save(doc);return true;
            case Keys.Control|Keys.P:Stick();return true;
            case Keys.Escape:if(drawing){drawing=false;canvas.Capture=false;canvas.Invalidate();}else Close();return true;
        }return base.ProcessCmdKey(ref msg,key);
    }
}
