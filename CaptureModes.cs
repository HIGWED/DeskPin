using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

partial class Picker {
    // OCR. The language follows the UI language and can be switched in the result window.
    async void Recognize(){
        CommitText();bar.Enabled=false;
        try {
            var langs=OcrEngine.AvailableRecognizerLanguages.ToList();
            if(langs.Count==0)throw new InvalidOperationException(L.T("Windows 没有安装文字识别语言。请在「设置 → 时间和语言 → 语言和区域」添加「中文(简体)」等语言，并在语言选项里安装 OCR（光学字符识别）。"));
            var lang=PickLanguage(langs);
            using(var image=Result()){
                string text=await Ocr(image,lang);if(IsDisposed)return;
                using(var dialog=new Form{Text=L.T("提取文字"),Size=new Size(Glyphs.Px(520),Glyphs.Px(360)),StartPosition=FormStartPosition.CenterParent,Font=Font}){
                    var pick=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
                    foreach(var l in langs)pick.Items.Add(L.T("识别语言：")+l.DisplayName+"（"+l.LanguageTag+"）");
                    pick.SelectedIndex=langs.IndexOf(lang);
                    var box=new TextBox{Dock=DockStyle.Fill,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=text};
                    var copy=new Button{Dock=DockStyle.Bottom,Height=Glyphs.Px(36),Text=L.T("复制文字"),Enabled=box.Text.Length>0};
                    copy.Click+=delegate{if(box.TextLength>0)Clipboard.SetText(box.Text);dialog.Close();};
                    var translate=new Button{Dock=DockStyle.Bottom,Height=Glyphs.Px(32),Text=L.T("用浏览器打开翻译（发送所选文字）"),Enabled=box.Text.Length>0};
                    translate.Click+=delegate{
                        string words=box.SelectionLength>0?box.SelectedText:box.Text;
                        if(words.Length>1500){MessageBox.Show(dialog,L.T("请先选中 1500 字以内的文字再翻译。"));return;}
                        if(words.Length>0)System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://translate.google.com/?sl=auto&tl="+(L.Ja?"ja":"zh-CN")+"&op=translate&text="+Uri.EscapeDataString(words)){UseShellExecute=true});
                    };
                    pick.SelectedIndexChanged+=async delegate{
                        // Copy and translate stay off until a real, non-empty result arrives.
                        var l=langs[pick.SelectedIndex];pick.Enabled=copy.Enabled=translate.Enabled=false;box.Text=L.T("正在识别…");bool ok=false;
                        try{string t=await Ocr(image,l);if(!box.IsDisposed){box.Text=t;ok=t.Trim().Length>0;}}
                        catch(Exception ex){if(!box.IsDisposed)box.Text=ex.Message;}
                        finally{if(!pick.IsDisposed){pick.Enabled=true;copy.Enabled=translate.Enabled=ok;}}
                    };
                    dialog.Controls.Add(box);dialog.Controls.Add(pick);dialog.Controls.Add(translate);dialog.Controls.Add(copy);dialog.ShowDialog(this);
                }
            }
        }catch(Exception ex){if(!IsDisposed)MessageBox.Show(this,ex.Message,L.T("文字识别"));}
        finally{if(!IsDisposed)bar.Enabled=true;}
    }
    // OCR follows the UI language: Japanese UI reads Japanese, Chinese UI reads simplified Chinese.
    static Language PickLanguage(List<Language> langs){
        string[] order=L.Ja?new[]{"ja","zh-Hans","zh-CN","zh"}:new[]{"zh-Hans","zh-CN","zh","ja"};
        foreach(string tag in order)foreach(var l in langs)if(l.LanguageTag.StartsWith(tag,StringComparison.OrdinalIgnoreCase))return l;
        return langs[0];
    }
    static async Task<string> Ocr(Bitmap source,Language lang){
        var engine=OcrEngine.TryCreateFromLanguage(lang);
        if(engine==null)throw new InvalidOperationException(L.T("无法使用这个识别语言。"));
        // Screen text is small; enlarging it first makes recognition much more reliable.
        double max=OcrEngine.MaxImageDimension,k=source.Height<1500?2:1;
        k=Math.Min(k,Math.Min(max/source.Width,max/source.Height));
        int w=Math.Max(1,(int)(source.Width*k)),h=Math.Max(1,(int)(source.Height*k));
        byte[] png;
        using(var big=new Bitmap(w,h,PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(big)){g.Clear(Color.White);g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;g.DrawImage(source,0,0,w,h);}
            using(var ms=new MemoryStream()){big.Save(ms,ImageFormat.Png);png=ms.ToArray();}
        }
        using(var stream=new InMemoryRandomAccessStream()){
            using(var writer=new DataWriter(stream)){writer.WriteBytes(png);await writer.StoreAsync();writer.DetachStream();}
            stream.Seek(0);var decoder=await BitmapDecoder.CreateAsync(stream);
            using(var pixels=await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied)){
                var result=await engine.RecognizeAsync(pixels);
                return string.Join(Environment.NewLine,result.Lines.Select(LineText));
            }
        }
    }
    static bool Cjk(char c){return (c>=0x2E80&&c<=0x9FFF)||(c>=0xF900&&c<=0xFAFF)||(c>=0xFF00&&c<=0xFFEF)||(c>=0x3000&&c<=0x303F);}
    // Windows OCR returns Chinese and Japanese one character per word; join those without spaces.
    static string LineText(OcrLine line){
        var sb=new StringBuilder();string prev=null;
        foreach(var word in line.Words){string t=word.Text;if(t.Length==0)continue;
            if(prev!=null&&!(Cjk(prev[prev.Length-1])&&Cjk(t[0])))sb.Append(' ');
            sb.Append(t);prev=t;}
        return sb.ToString();
    }
    [DllImport("user32")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint vk);
    [DllImport("user32")]static extern bool UnregisterHotKey(IntPtr h,int id);
    Timer timer;Bitmap lastPage,longImage,candidate;bool candidateHandled;GifWriter movie;DateTime started;int recorded;
    bool live,video,across;
    // across: horizontal scroll capture, pages are joined left to right instead of top to bottom.
    void Live(bool gif,bool sideways=false){
        CommitText();string tip=gif?L.T("开始后录制选区，F8 完成，F9 取消。最多录制 45 秒。"):sideways?L.T("开始后在原窗口向右滚动（可用 Shift + 滚轮或拖动横向滚动条），每次保留至少三分之一重叠区域，停顿片刻会自动拼接，也可按 F7 手动接一屏。F8 完成并编辑长图，F9 取消。选区应避开固定的侧边栏。"):L.T("开始后在原窗口向下滚动，每次保留至少三分之一重叠区域，停顿片刻会自动拼接，也可按 F7 手动接一屏。F8 完成并编辑长图，F9 取消。选区应避开固定标题栏。");
        if(MessageBox.Show(this,tip,gif?L.T("录制 GIF"):sideways?L.T("横向滚动截图"):L.T("滚动长截图"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        video=gif;across=!gif&&sideways;
        if((!gif&&!RegisterHotKey(Handle,77,0x4000,(uint)Keys.F7))||!RegisterHotKey(Handle,78,0x4000,(uint)Keys.F8)||!RegisterHotKey(Handle,79,0x4000,(uint)Keys.F9)){
            ReleaseKeys();MessageBox.Show(this,L.T("F7、F8 或 F9 已被其他程序占用。"));return;
        }
        try{
            if(gif)movie=new GifWriter();else{lastPage=frame.Clone(selection,PixelFormat.Format32bppArgb);longImage=Result();}
            live=true;Opacity=0;TopMost=false;started=DateTime.UtcNow;recorded=0;
            timer=new Timer{Interval=gif?200:350};timer.Tick+=delegate{if(video)CaptureVideo();else AutoPage();};timer.Start();
        }catch(Exception ex){StopLive(false);MessageBox.Show(this,ex.Message);}
    }
    void ReleaseKeys(){foreach(int id in new[]{77,78,79})UnregisterHotKey(Handle,id);}
    Bitmap Sample(){
        var b=new Bitmap(selection.Width,selection.Height,PixelFormat.Format32bppArgb);
        try{using(var g=Graphics.FromImage(b))g.CopyFromScreen(PointToScreen(selection.Location),Point.Empty,b.Size);return b;}
        catch{b.Dispose();throw;}
    }
    void CaptureVideo(){
        try{
            using(var b=Sample())movie.Append(b);recorded++;
            if((DateTime.UtcNow-started).TotalSeconds>=45||movie.Length>=100L*1024*1024)StopLive(true);
        }catch(Exception ex){StopLive(false);MessageBox.Show(this,ex.Message,L.T("录制失败"));}
    }
    internal static int FindShift(Bitmap prev,Bitmap next){return FindShift(prev,next,false);}
    // Finds how far the content moved up (or left, when across) between two samples; -1 if no match.
    internal static int FindShift(Bitmap prev,Bitmap next,bool across){
        if(prev.Width!=next.Width||prev.Height!=next.Height)return -1;
        // "Along" is the scroll direction, "side" the other axis.
        int along=across?prev.Width:prev.Height,side=across?prev.Height:prev.Width;if(along<8)return -1;
        double best=double.MaxValue;int shift=-1;
        for(int d=0;d<=along*2/3;d++){
            long cost=0;int n=0;int lines=Math.Min(18,along-d);
            for(int i=0;i<lines;i++){int p=(i+1)*(along-d)/(lines+1);
                for(int j=1;j<=12;j++){int q=j*(side-1)/13;
                    var a=across?prev.GetPixel(p+d,q):prev.GetPixel(q,p+d);var b=across?next.GetPixel(p,q):next.GetPixel(q,p);
                    cost+=Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);n++;
                }
            }
            double score=(double)cost/(3*n);if(score<best){best=score;shift=d;if(score==0)break;}
        }return best<=7?shift:-1;
    }
    static bool SamePage(Bitmap a,Bitmap b){
        if(a==null)return false;
        for(int y=1;y<=16;y++)for(int x=1;x<=13;x++){
            int cx=x*(a.Width-1)/14,cy=y*(a.Height-1)/17;
            if(a.GetPixel(cx,cy)!=b.GetPixel(cx,cy))return false;
        }return true;
    }
    void AutoPage(){
        try{using(var page=Sample()){
            if(!SamePage(candidate,page)){if(candidate!=null)candidate.Dispose();candidate=(Bitmap)page.Clone();candidateHandled=false;return;}
            if(candidateHandled)return;candidateHandled=true;MergePage(page,false);
        }}catch(Exception ex){StopLive(false);MessageBox.Show(this,ex.Message);}
    }
    void AppendPage(){
        try{using(var page=Sample())MergePage(page,true);}
        catch(Exception ex){StopLive(false);MessageBox.Show(this,ex.Message);}
    }
    void MergePage(Bitmap b,bool manual){
            int d=FindShift(lastPage,b,across);
            if(d==0){if(manual)System.Media.SystemSounds.Beep.Play();return;}
            if(d<0){if(manual)System.Media.SystemSounds.Exclamation.Play();return;}
            int w=across?longImage.Width+d:b.Width,h=across?b.Height:longImage.Height+d;
            if((long)w*h>32000000||w>32000||h>32000){StopLive(true);return;}
            var merged=new Bitmap(w,h);using(var g=Graphics.FromImage(merged)){
                g.DrawImageUnscaled(longImage,0,0);
                if(across)g.DrawImage(b,new Rectangle(longImage.Width,0,d,b.Height),new Rectangle(b.Width-d,0,d,b.Height),GraphicsUnit.Pixel);
                else g.DrawImage(b,new Rectangle(0,longImage.Height,b.Width,d),new Rectangle(0,b.Height-d,b.Width,d),GraphicsUnit.Pixel);}
            longImage.Dispose();longImage=merged;lastPage.Dispose();lastPage=(Bitmap)b.Clone();System.Media.SystemSounds.Asterisk.Play();
    }
    void StopLive(bool keep){
        live=false;ReleaseKeys();if(timer!=null){timer.Stop();timer.Dispose();timer=null;}
        Opacity=1;TopMost=true;Activate();
        try{
            if(keep&&video&&recorded>0){
                using(var d=new SaveFileDialog{Filter=L.T("GIF 动图|*.gif"),FileName=L.T("录屏_")+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".gif"})
                    if(d.ShowDialog(this)==DialogResult.OK){movie.Save(d.FileName);Close();}
            }else if(keep&&!video&&longImage!=null){Desk.Edit((Bitmap)longImage.Clone(),PointToScreen(selection.Location));Close();}
        }finally{ReleaseMedia();}
    }
    void ReleaseMedia(){candidateHandled=false;if(candidate!=null){candidate.Dispose();candidate=null;}if(movie!=null){movie.Dispose();movie=null;}if(lastPage!=null){lastPage.Dispose();lastPage=null;}if(longImage!=null){longImage.Dispose();longImage=null;}}
    protected override void WndProc(ref Message m){
        if(live&&m.Msg==0x312){int id=m.WParam.ToInt32();if(id==77)AppendPage();else if(id==78||id==79){if(id==78&&!video)AppendPage();if(live)StopLive(id==78);}return;}base.WndProc(ref m);
    }
    protected override void OnFormClosed(FormClosedEventArgs e){if(live){ReleaseKeys();if(timer!=null)timer.Dispose();ReleaseMedia();}base.OnFormClosed(e);}
}

// Each frame uses its own palette. GIF image data is already LZW-encoded by GDI+.
sealed class GifWriter:IDisposable {
    readonly MemoryStream output=new MemoryStream();bool first=true;
    public long Length{get{return output.Length;}}
    public void Append(Bitmap frame){
        using(var buf=new MemoryStream()){frame.Save(buf,ImageFormat.Gif);byte[] a=buf.ToArray();
            int table=(a[10]&128)!=0?3*(2<<(a[10]&7)):0,at=13+table;
            while(a[at]==0x21){at+=2;while(a[at]!=0)at+=1+a[at];at++;}
            if(a[at]!=0x2c)throw new InvalidDataException("无效 GIF 图像。");
            if(first){output.Write(Encoding.ASCII.GetBytes("GIF89a"),0,6);output.Write(a,6,7+table);
                byte[] loop={33,255,11,78,69,84,83,67,65,80,69,50,46,48,3,1,0,0,0};output.Write(loop,0,loop.Length);first=false;}
            byte[] ctl={33,249,4,4,20,0,0,0};output.Write(ctl,0,ctl.Length);output.Write(a,at,9);
            byte packed=a[at+9];if((packed&128)!=0){output.WriteByte(packed);at+=10;}
            else{output.WriteByte((byte)((packed&64)|128|(a[10]&7)));output.Write(a,13,table);at+=10;}
            output.Write(a,at,a.Length-at-1);
        }
    }
    public void Save(string file){using(var f=File.Create(file)){output.WriteTo(f);f.WriteByte(59);}}
    public void Dispose(){output.Dispose();}
}
