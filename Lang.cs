using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

// UI language. Chinese text in the code is the key; Japanese comes from the table below.
static class L {
    public static bool Ja;
    static string SettingsPath{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"DeskPin","settings.txt");}}
    public static void Load(){
        try{if(File.Exists(SettingsPath)){Ja=File.ReadAllText(SettingsPath).Trim()=="ja";return;}}catch(Exception){}
        Ja=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ja";
    }
    public static void Set(bool ja){
        Ja=ja;
        try{Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));File.WriteAllText(SettingsPath,ja?"ja":"zh");}catch(Exception){}
    }
    public static string T(string zh){string s;return Ja&&table.TryGetValue(zh,out s)?s:zh;}
    static readonly Dictionary<string,string> table=new Dictionary<string,string>{
        {"截图贴图","DeskPin スクショ"},
        {"PNG 图片|*.png|JPEG 图片|*.jpg","PNG 画像|*.png|JPEG 画像|*.jpg"},
        {"截图_","スクショ_"},
        {"区域截图","範囲選択"},{"窗口截图","ウィンドウ"},{"整个桌面","全画面"},
        {"打开控制台","メイン画面を開く"},{"退出","終了"},{"语言","言語"},
        {"Ctrl + Alt + A   截图","Ctrl + Alt + A   キャプチャ"},
        {"Ctrl + Alt + A 已被占用，改用 Ctrl + Alt + Q","Ctrl + Alt + A は使用中のため、Ctrl + Alt + Q を使います"},
        {"快捷键已被占用，请用按钮或托盘菜单截图","ショートカットが使用中です。ボタンかトレイメニューから撮影してください"},
        {"最小化后在托盘运行。关闭此窗口将退出并关闭贴图。","最小化するとトレイで動作します。このウィンドウを閉じると終了し、ピンも閉じます。"},
        {"无法读取当前桌面。请在已解锁的交互式 Windows 桌面重试。","デスクトップを取得できません。ロック解除された Windows デスクトップで再試行してください。"},
        {"截图失败","キャプチャ失敗"},
        {"截图编辑","画像の編集"},
        {"画笔","ペン"},{"直线","直線"},{"箭头","矢印"},{"矩形","四角形"},{"椭圆","楕円"},{"文字","テキスト"},{"马赛克","モザイク"},
        {"遮盖","塗りつぶし"},{"裁剪","切り抜き"},{"颜色","色"},{"编号","番号"},{"移动","移動"},{"移动选区","範囲を移動"},
        {"撤销","元に戻す"},{"重做","やり直し"},{"复制","コピー"},{"保存…","保存…"},{"保存","保存"},{"取消","キャンセル"},
        {"贴到桌面","デスクトップに貼る"},{"更新贴图","ピンを更新"},{"钉在桌面","デスクトップにピン留め"},
        {"完成 · 复制","完了・コピー"},{"完成","完了"},{"完成编辑","編集を終了"},{"更多工具","その他のツール"},
        {"滚动长截图","スクロールキャプチャ"},{"录制 GIF","GIF 録画"},{"提取文字 OCR","文字認識 (OCR)"},
        {"缩小","縮小"},{"放大","拡大"},{"原始大小","元のサイズ"},{"点击恢复原始大小","クリックで元のサイズに戻す"},
        {"粗细","太さ"},{"红色","赤"},{"橙色","オレンジ"},{"黄色","黄"},{"绿色","緑"},{"蓝色","青"},{"紫色","紫"},{"黑色","黒"},{"白色","白"},
        {"选择画笔、文字和遮盖颜色","ペン・テキスト・塗りつぶしの色を選択"},
        {"拖出文字框后输入，Enter 写入，Shift+Enter 换行","枠をドラッグして入力。Enter で確定、Shift+Enter で改行"},
        {"按住左键拖动","左ボタンでドラッグ"},{"已复制图片","画像をコピーしました"},
        {"桌面贴图","ピン"},{"编辑贴图","ピンを編集"},{"置顶","最前面に表示"},{"另存为…","名前を付けて保存…"},{"关闭贴图","ピンを閉じる"},
        {"Windows 没有安装文字识别语言。请在「设置 → 时间和语言 → 语言和区域」添加「中文(简体)」等语言，并在语言选项里安装 OCR（光学字符识别）。",
         "Windows に文字認識の言語がインストールされていません。「設定 → 時刻と言語 → 言語と地域」で日本語や中国語(簡体字)を追加し、言語オプションで OCR（光学式文字認識）をインストールしてください。"},
        {"提取文字","文字認識"},{"识别语言：","認識言語："},{"复制文字","テキストをコピー"},
        {"用浏览器打开翻译（发送所选文字）","ブラウザで翻訳（選択したテキストを送信）"},
        {"请先选中 1500 字以内的文字再翻译。","翻訳するテキストを 1500 文字以内で選択してください。"},
        {"正在识别…","認識中…"},{"文字识别","文字認識"},{"无法使用这个识别语言。","この認識言語は使用できません。"},
        {"开始后录制选区，F8 完成，F9 取消。最多录制 45 秒。","開始すると選択範囲を録画します。F8 で完了、F9 でキャンセル。最長 45 秒です。"},
        {"开始后在原窗口向下滚动，每次保留至少三分之一重叠区域，停顿片刻会自动拼接，也可按 F7 手动接一屏。F8 完成并编辑长图，F9 取消。选区应避开固定标题栏。",
         "開始後、元のウィンドウを下へスクロールしてください。毎回 3 分の 1 以上重なるようにし、少し止まると自動でつなぎます。F7 で手動追加もできます。F8 で完了して編集、F9 でキャンセル。固定ヘッダーは選択範囲から外してください。"},
        {"F7、F8 或 F9 已被其他程序占用。","F7・F8・F9 のいずれかが他のアプリで使用中です。"},
        {"录制失败","録画失敗"},{"GIF 动图|*.gif","GIF アニメ|*.gif"},{"录屏_","録画_"},
    };
}
