; 文件夹标记 —— 安装包外壳
;
; 3.0 起安装器和卸载器都是 WinUI 3 窗口，界面在 Services/Installer.cs 与
; ui/SetupWindow.xaml / ui/UninstallWindow.xaml 里。Inno 在这里只做三件事：
;   1. 把程序文件压缩成一个 exe（LZMA2）
;   2. 运行时解到 %LOCALAPPDATA%\FolderMarker\_setup，期间显示一张 WinUI 风格的启动卡（下面 BuildCard）
;   3. 拉起 _setup 里的 FolderMarker.exe setup，然后自己退出（收尾由那个进程负责）
;
; 真正的落地动作（复制、注册表、快捷方式、msix、卸载项）都在 C# 里，
; 卸载器也是同一个 exe 的 uninstall 命令，不再由 Inno 生成 unins000.exe。
; 独立入口 Uninstall.exe 随负载复制，打开现有卸载界面；不创建开始菜单卸载快捷方式。

#define MyAppName "文件夹标记"
#define MyAppVersion "3.2.2"

[Setup]
AppId={{8F3A5C21-7B4D-4E96-9A1E-2D6C4B8F0A31}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductVersion={#MyAppVersion}.0
AppPublisher=FolderMarker
; 解压到一个固定的、Inno 不会自动清理的目录。
; 不能用 {tmp}：Inno 退出时会递归删掉自己的临时目录，而那时安装窗口还在跑，
; 结果是「没被锁住的 dll 全被删掉，正在用的 exe 留下来」—— 点安装必崩
; （System.Linq.dll 就是这么没的，FileNotFoundException）。
; 同理，[Files] 上的 deleteafterinstall 也不能用，清理交给安装窗口自己。
DefaultDirName={localappdata}\FolderMarker\_setup
; 只解压，不问路径：真正的安装位置在 WinUI 安装界面里，是固定的 per-user 目录
DisableDirPage=yes
DisableProgramGroupPage=yes
; 欢迎页保留：Inno 在「所有页面都关掉」时会强行显示准备页并等用户点按钮，
; 所以留一页当入口，窗口一 Show 就自己翻到解压页。
DisableWelcomePage=no
DisableReadyPage=yes
DisableFinishedPage=yes
DisableReadyMemo=yes
DisableStartupPrompt=yes
; 关键：这个包不安装任何东西，卸载项由 C# 写（指向 FolderMarker.exe uninstall）
Uninstallable=no
CreateUninstallRegKey=no
PrivilegesRequired=lowest
OutputDir=dist
OutputBaseFilename=FolderMarker-setup-v{#MyAppVersion}
SetupIconFile=icons\app.ico
Compression=lzma2/normal
SolidCompression=no
LanguageDetectionMethod=none
ShowLanguageDialog=no

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
; 全部解到 {localappdata}\FolderMarker\_setup。
; 这里一个 deleteafterinstall 都不能加：Inno 会在自己退出时删这些文件，
; 而那会儿安装窗口还在跑，删到最后就是「部分 dll 没了、exe 还活着」。
; 收尾由安装窗口在关闭时自己删整个 _setup 目录（见 SetupWindow.ScheduleSetupCleanup）。
Source: "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\*"; DestDir: "{app}"; \
  Flags: ignoreversion recursesubdirs createallsubdirs; \
  Excludes: "*.pdb,createdump.exe,*.log,*.dmp,*.ilk,*.obj,verify_shots\*"
Source: "icons\*.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
; 二级菜单三个图标的亮/暗两版，随系统主题反转（托盘切注册表 / COM 动态返回）
Source: "icons\submenu\*.ico"; DestDir: "{app}\icons\submenu"; Flags: ignoreversion
Source: "build\FolderMarker.Shell.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "build\FolderMarker.cer"; DestDir: "{app}\resources"; Flags: ignoreversion
Source: "dist\FolderMarkerShell.msix"; DestDir: "{app}"; Flags: ignoreversion
Source: "tools\RegisterMenu.ps1"; DestDir: "{app}\resources"; Flags: ignoreversion
; 新版菜单父项 logo 全套：logo.png 主图 + targetsize-{16..256}_altform-unplated /
; altform-lightunplated 变体。ExternalLocation 的 resources.pri 会索引它们；
; 缺这些变体时 Explorer 就 fallback 到 plated 版本、镀主题强调色底。
; 只打 logo.png 一张是不够的 —— 重装后外部目录缺变体，图标又被镀色。
Source: "packaging\Assets\logo.png"; DestDir: "{app}\Assets"; Flags: ignoreversion
Source: "packaging\Assets\logo.*"; DestDir: "{app}\Assets"; Flags: ignoreversion
; 安装窗专用：圆角矩形底主图标。logo.png 是新版菜单的去底白文件夹，不能共用。
Source: "packaging\Assets\app-hero.png"; DestDir: "{app}\Assets"; Flags: ignoreversion

; 启动卡图标：普通版（降级用，预合成 Mica 近似色）+ 色键版（真 Mica 用，背景被抠掉）。
; 尺寸覆盖 100/125/150/200/300% DPI，1:1 绘制、不缩放 —— 缩放插值会混出
; 「不是精确色键色」的过渡像素，LWA_COLORKEY 抠不掉，图标就会有一圈黑描边。
; dontcopy：只有脚本调 ExtractTemporaryFile 时才取出来。
Source: "packaging\card-logo-56.png"; Flags: dontcopy
Source: "packaging\card-logo-70.png"; Flags: dontcopy
Source: "packaging\card-logo-84.png"; Flags: dontcopy
Source: "packaging\card-logo-112.png"; Flags: dontcopy
Source: "packaging\card-logo-168.png"; Flags: dontcopy

Source: "packaging\card-logo-dark-56.png"; Flags: dontcopy
Source: "packaging\card-logo-dark-70.png"; Flags: dontcopy
Source: "packaging\card-logo-dark-84.png"; Flags: dontcopy
Source: "packaging\card-logo-dark-112.png"; Flags: dontcopy
Source: "packaging\card-logo-dark-168.png"; Flags: dontcopy

Source: "packaging\card-logo-key-56.png"; Flags: dontcopy
Source: "packaging\card-logo-key-70.png"; Flags: dontcopy
Source: "packaging\card-logo-key-84.png"; Flags: dontcopy
Source: "packaging\card-logo-key-112.png"; Flags: dontcopy
Source: "packaging\card-logo-key-168.png"; Flags: dontcopy

Source: "packaging\card-logo-key-dark-56.png"; Flags: dontcopy
Source: "packaging\card-logo-key-dark-70.png"; Flags: dontcopy
Source: "packaging\card-logo-key-dark-84.png"; Flags: dontcopy
Source: "packaging\card-logo-key-dark-112.png"; Flags: dontcopy
Source: "packaging\card-logo-key-dark-168.png"; Flags: dontcopy

; 降级路径的材质底图：浅/深 × 1x/2x（tools/make_card_bg.py 生成）
Source: "packaging\card-bg-1x.png"; Flags: dontcopy
Source: "packaging\card-bg-2x.png"; Flags: dontcopy
Source: "packaging\card-bg-dark-1x.png"; Flags: dontcopy
Source: "packaging\card-bg-dark-2x.png"; Flags: dontcopy

[Code]
const
  // 尺寸按 WinUI 的字号阶梯来：标题 18px（SubtitleTextBlockStyle 一档）、
  // 正文/说明 12px（Caption）、进度条 3px（和 ui/SetupWindow.xaml 的 Bar 一致）。
  // 卡片 440x172，四周留白 28 —— 比原来的 476x232 紧一圈，少一片空场。
  CARD_W   = 460;
  CARD_H   = 180;
  CARD_PAD = 28;

  CLR_BG     = $00F7F3F1;   // #F1F3F7：实测的真 Mica 浅色底，位图加载失败时用它兜底
  CLR_TITLE  = $001A1A1A;   // TextFillColorPrimary
  CLR_SUB    = $005D5D5D;   // TextFillColorSecondary
  CLR_TRACK  = $00E6E6E6;   // 进度条轨道
  CLR_ACCENT = $00B85F00;   // #005FB8 AccentFillColorDefault

  // 深色主题的一套：底色取自真 WinUI 窗口深色 Mica 的实测值 #271A2E。
  // 深色下必须整体翻色，否则安装窗口是深紫黑、启动卡是浅灰，一眼就不是一个程序。
  CLR_BG_DARK     = $002E1A27;   // #271A2E
  CLR_TITLE_DARK  = $00F5F5F5;   // TextFillColorPrimary (dark)
  CLR_SUB_DARK    = $00C8C8C8;   // TextFillColorSecondary (dark)
  CLR_TRACK_DARK  = $004A4A4A;
  CLR_ACCENT_DARK = $00FFCD60;   // #60CDFF，深色下的亮强调色
  CLR_BORDER_DARK = $00424242;   // DWM 1px 描边（深色）

var
  LaunchFailed: Boolean;
  Bg, Logo: TBitmapImage;
  LblTitle, LblSub, LblState, LblPct: TLabel;
  BarTrack, BarFill: TPanel;
  TrackW: Integer;
  Dark: Boolean;
  RealMica: Boolean;
  LastPct: Integer;

function PostMessage(hWnd: HWND; Msg: UINT; wParam: Longint; lParam: Longint): Boolean;
  external 'PostMessageW@user32.dll stdcall';

function GetSystemMetrics(nIndex: Integer): Integer;
  external 'GetSystemMetrics@user32.dll stdcall';

// 启动卡必须跟着系统主题翻色。AppsUseLightTheme = 0 就是深色；
// 读不到（老系统 / 权限问题）按浅色走，和之前的版本一致。
function IsDarkTheme: Boolean;
var
  V: Cardinal;
begin
  Result := False;
  try
    if RegQueryDWordValue(HKCU,
      'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize',
      'AppsUseLightTheme', V) then
      Result := (V = 0);
  except
  end;
end;

function CreateRoundRectRgn(X1, Y1, X2, Y2, W, H: Integer): THandle;
  external 'CreateRoundRectRgn@gdi32.dll stdcall';

// 第三个参数是 BOOL（4 字节），不能写 Boolean（1 字节），否则参数错位、调用必失败。
function SetWindowRgn(hWnd: HWND; hRgn: THandle; bRedraw: Integer): Integer;
  external 'SetWindowRgn@user32.dll stdcall';

function DwmSetWindowAttribute(hWnd: HWND; Attr: DWORD; var Value: Integer;
  Size: DWORD): Longint;
  external 'DwmSetWindowAttribute@dwmapi.dll stdcall';

function GetWindowLongW(hWnd: HWND; nIndex: Integer): Longint;
  external 'GetWindowLongW@user32.dll stdcall';

function SetWindowLongW(hWnd: HWND; nIndex: Integer; nv: Longint): Longint;
  external 'SetWindowLongW@user32.dll stdcall';

function SetWindowPos(hWnd: HWND; After: HWND; X, Y, CX, CY: Integer;
  Flags: UINT): Boolean;
  external 'SetWindowPos@user32.dll stdcall';

function SetLayeredWindowAttributes(hWnd: HWND; crKey: Longint;
  bAlpha: Byte; dwFlags: DWORD): Boolean;
  external 'SetLayeredWindowAttributes@user32.dll stdcall';

// 页面一出来就自己点下一步，手不用碰键盘鼠标。
procedure AutoAdvance;
begin
  try
    WizardForm.NextButton.Enabled := True;
    PostMessage(WizardForm.NextButton.Handle, $00F5, 0, 0);   // BM_CLICK
  except
  end;
end;

// 向导自带的部件必须反复收：Inno 每次切页都会把 MainPanel 和三个按钮重新显示出来，
// 只在初始化里收一次的话，解压一开始「取消」就会自己冒回右下角（上一版就是这样）。
// 除了隐藏，还把按钮挪到卡片外面 —— Visible 会被 Inno 改回来，坐标不会。
procedure HideChrome;
begin
  try WizardForm.MainPanel.Visible := False; except end;
  try WizardForm.CancelButton.Visible := False; except end;
  try WizardForm.CancelButton.Enabled := False; except end;
  try WizardForm.CancelButton.Left := -3000; except end;
  try WizardForm.NextButton.Visible := False; except end;
  try WizardForm.NextButton.Left := -3000; except end;
  try WizardForm.BackButton.Visible := False; except end;
  try WizardForm.BackButton.Left := -3000; except end;
end;

// 圆角与描边全部交给 DWM：
//   33 = DWMWA_WINDOW_CORNER_PREFERENCE，2 = DWMWCP_ROUND（带抗锯齿，跟着系统走）
//   34 = DWMWA_BORDER_COLOR，画那圈 1px 边
// 注意别为了「让 DWM 认为这是正常窗口」去补 WS_THICKFRAME —— 加了之后 DWM 会在
// 客户区顶上留一条 6px 的标题栏/边框带，颜色跟壁纸和强调色乱混，看起来就是一条脏边。
// 实测不补也能拿到圆角、描边和阴影。
procedure StripCaption;
var
  Style: Integer;
begin
  try
    Style := GetWindowLongW(WizardForm.Handle, -16);   // GWL_STYLE
    Style := Style and (not $00C00000);                // ~(WS_BORDER or WS_DLGFRAME)
    SetWindowLongW(WizardForm.Handle, -16, Style);
    // 改样式后必须 FRAMECHANGED，DWM 才会按新边框重算。
    SetWindowPos(WizardForm.Handle, 0, 0, 0, 0, 0,
      $0002 or $0001 or $0004 or $0020);               // NOMOVE|NOSIZE|NOZORDER|FRAMECHANGED
  except
  end;
end;

procedure SizeCard(W, H: Integer);
begin
  try
    WizardForm.ClientWidth := W;
    WizardForm.ClientHeight := H;
  except
  end;
end;

// 圆角 + 描边：
//   1. DWMWA_WINDOW_CORNER_PREFERENCE(33) = DWMWCP_ROUND(2)，Win11 的原生圆角，
//      带抗锯齿，还能吃到系统给窗口的阴影；Win10 上这个属性不存在，退回 SetWindowRgn。
//   2. DWMWA_BORDER_COLOR(34) 交给 DWM 画 1px 边：浅色 #E0E0E0、深色 #424242。
//      自己用 TPanel 画的话四角会被裁出白点（踩过）。
// ===== 真 Mica =====
// 38 = DWMWA_SYSTEMBACKDROP_TYPE，2 = DWMSBT_MAINWINDOW。这个属性 Inno 窗口是能设的
// （外部诊断过：设完读回就是 2，hr=0），但光设没用 —— Inno 一定会把客户区刷成
// 不透明实色，把 DWM 画在窗口底下的材质盖死。WizardForm.Color := clNone 也只是刷成纯黑。
//
// 破法：给窗口加 WS_EX_LAYERED + LWA_COLORKEY，把 Inno 刷的那层底色抠成 alpha=0。
// 于是客户区变成透明，DWM 画的 Mica 就透出来了；文字/图标/进度条不是色键色，照常可见。
// 三个必须一起对的细节：
//   1. 20 = DWMWA_USE_IMMERSIVE_DARK_MODE 要按主题设，不设的话 DWM 一律画浅色 Mica。
//   2. 色键只能用中性色：深色用纯黑、浅色用纯白。用彩色（试过品红）时 ClearType
//      会把背景色混进字体的子像素抗锯齿，整行字变成彩色轮廓。
//   3. 色键色本身不能出现在图标里，图标 PNG 仍用接近 Mica 的不透明底色预合成。
//
// 降级：只有 Win11 22H2+ 且开了透明效果、且 DWM 接受 38 才走这条路；
// 否则退回实色 + 预烘的材质位图，绝不能把纯黑/纯白色键露给用户。

function CanUseRealMica: Boolean;
var
  S: String;
  Trans: Cardinal;
  Pref: Integer;
  R: Longint;
begin
  Result := False;
  try
    if not RegQueryStringValue(HKLM,
      'SOFTWARE\Microsoft\Windows NT\CurrentVersion',
      'CurrentBuildNumber', S) then
      Exit;
    if StrToIntDef(S, 0) < 22621 then Exit;      // Win11 22H2 起才有 system backdrop
    if RegQueryDWordValue(HKCU,
      'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize',
      'EnableTransparency', Trans) then
      if Trans = 0 then Exit;
    Pref := 2;
    R := DwmSetWindowAttribute(WizardForm.Handle, 38, Pref, 4);
    if R <> 0 then Exit;
    Result := True;
  except
  end;
end;

procedure ApplyMicaLayer;
var
  Ex, DarkMode, Pref, NoAnim: Integer;
  Key: Longint;
begin
  try
    // 3 = DWMWA_TRANSITIONS_FORCEDISABLED：关掉窗口出现/切换的过渡动画。
    // layered + colorkey 的窗口在动画期间由 DWM 逐帧重新合成，看着就是卡帧。
    NoAnim := 1;
    DwmSetWindowAttribute(WizardForm.Handle, 3, NoAnim, 4);
    if Dark then DarkMode := 1 else DarkMode := 0;
    DwmSetWindowAttribute(WizardForm.Handle, 20, DarkMode, 4);
    Pref := 2;                                    // 切页改样式后再确认一次
    DwmSetWindowAttribute(WizardForm.Handle, 38, Pref, 4);
  except
  end;
  try
    Ex := GetWindowLongW(WizardForm.Handle, -20);
    SetWindowLongW(WizardForm.Handle, -20, Ex or $00080000);   // WS_EX_LAYERED
    if Dark then Key := $00000000 else Key := $00FFFFFF;
    SetLayeredWindowAttributes(WizardForm.Handle, Key, 0, $00000001);
  except
  end;
end;

// 不支持真 Mica 时的兜底：铺一张烘好的材质位图（tools/make_card_bg.py 生成）。
procedure LoadFallbackBg(W, H: Integer);
var
  F, Tag: String;
begin
  try
    if Dark then Tag := 'dark-' else Tag := '';
    Bg := TBitmapImage.Create(WizardForm);
    Bg.Parent := WizardForm;
    Bg.Left := 0;
    Bg.Top := 0;
    Bg.Width := W;
    Bg.Height := H;
    Bg.Stretch := True;
    Bg.Center := False;
    if ScaleX(CARD_W) > CARD_W then
      F := 'card-bg-' + Tag + '2x.png'
    else
      F := 'card-bg-' + Tag + '1x.png';
    ExtractTemporaryFile(F);
    Bg.PngImage.LoadFromFile(ExpandConstant('{tmp}\') + F);
  except
  end;
end;

procedure ApplyRounding;
var
  Pref, R, NoBorder: Integer;
  WW, HH: Integer;
begin
  WW := WizardForm.Width;
  HH := WizardForm.Height;

  // DWMWA_BORDER_COLOR：交给 DWM 画那圈 1px 边，它会跟着圆角走。
  // 自己用 TPanel 画的话四角会被裁出白点（踩过）。
  if Dark then
    NoBorder := CLR_BORDER_DARK                       // COLORREF: 0x00BBGGRR
  else
    NoBorder := $00E0E0E0;
  try DwmSetWindowAttribute(WizardForm.Handle, 34, NoBorder, 4); except end;

  try
    Pref := 2;                                         // DWMWCP_ROUND
    R := DwmSetWindowAttribute(WizardForm.Handle, 33, Pref, 4);
  except
    R := -1;
  end;

  if R <> 0 then
  begin
    try
      SetWindowRgn(WizardForm.Handle,
        CreateRoundRectRgn(0, 0, WW + 1, HH + 1, ScaleX(16), ScaleY(16)), 1);
    except
    end;
  end;
end;

// 卡片的「材质」是一张烘好的位图（packaging/card-bg-*.png，tools/make_card_bg.py 生成）。
//
// WinUI 安装窗口的 Mica 由 DWM 画在窗口底层，前提是窗口自己不刷客户区；
// Inno 的向导窗体一定会刷（试过 Color := clNone，整块变黑，材质透不出来），
// 所以这张卡拿不到 DWM 的真 Mica。改成把实测到的 Mica 表面烘成位图：
// 浅色 #F1F3F7 / 深色 #271A2E（tools/probe_mica_color.ps1 从真窗口上采的），
// 加上上亮下暗的渐变、一层细颗粒噪点、四角轻暗角。少了噪点就是塑料。
// 按 HKCU\...\Themes\Personalize\AppsUseLightTheme 选浅/深两套；
// 底色、图标（预合成底色）、文字、进度条、DWM 描边都跟着翻，不能只换底图。
//
// 为什么不用 TPanel 拼渐变：Inno 的 TPanel 是窗口控件，会盖在 windowless 的
// TLabel 上面（实测整卡文字全没了）。TBitmapImage 是 windowless 的，
// 第一个建、z-order 在最底，后面的 Transparent 标签才能画在它上面。

function MakeLabel(X, Y, Pt: Integer; Clr: Longint; Bold: Boolean; Txt: String): TLabel;
begin
  Result := TLabel.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.AutoSize := True;
  Result.Transparent := True;
  Result.Caption := Txt;
  // 中文必须显式用「微软雅黑 UI」。写 Segoe UI 让 GDI 自动回落的话，
  // 粗体一路会落到宋体上（实测标题变成宋体加粗，一眼就不是 WinUI）。
  // WinUI 3 里的中文本来也是这套字形。
  Result.Font.Name := 'Microsoft YaHei UI';
  Result.Font.Size := Pt;
  Result.Font.Color := Clr;
  if Bold then
    Result.Font.Style := [fsBold];
  Result.Left := X;
  Result.Top := Y;
end;

function MakeBar(X, Y, W, H: Integer; Clr: Longint): TPanel;
begin
  Result := TPanel.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.Left := X;
  Result.Top := Y;
  Result.Width := W;
  Result.Height := H;
  Result.Caption := '';
  Result.BevelOuter := bvNone;
  Result.BevelInner := bvNone;
  // 不关掉的话 TPanel 会画主题背景，Color 完全不生效（进度条会整个消失）。
  Result.ParentBackground := False;
  Result.Color := Clr;
end;

// 把向导窗口整个改造成一张 WinUI 风格的启动卡：
// 无边框、圆角、无系统描边，按系统主题铺一层材质底，再放图标、标题、副标题和细进度条。
procedure BuildCard;
var
  W, H, Pad, LogoPx, TextX: Integer;
  F, ThemeTag, LogoPrefix: String;
  LogoFilePx: Integer;
  CTitle, CSub, CTrack, CAccent: Longint;
begin
  W := ScaleX(CARD_W);
  H := ScaleY(CARD_H);
  Pad := ScaleX(CARD_PAD);
  RealMica := CanUseRealMica;

  if Dark then
  begin
    ThemeTag := 'dark-';
    CTitle := CLR_TITLE_DARK;
    CSub := CLR_SUB_DARK;
    CTrack := CLR_TRACK_DARK;
    CAccent := CLR_ACCENT_DARK;
  end
  else
  begin
    ThemeTag := '';
    CTitle := CLR_TITLE;
    CSub := CLR_SUB;
    CTrack := CLR_TRACK;
    CAccent := CLR_ACCENT;
  end;

  with WizardForm do
  begin
    BorderStyle := bsNone;
    if RealMica then
    begin
      // 色键色：会被 LWA_COLORKEY 抠成透明，露出 DWM 画的 Mica
      if Dark then Color := $00000000 else Color := $00FFFFFF;
    end
    else if Dark then
      Color := CLR_BG_DARK
    else
      Color := CLR_BG;
    // 原装的向导部件全部收起来：横幅、页面笔记本、底部按钮条。
    try Bevel.Visible := False; except end;
    try OuterNotebook.Visible := False; except end;
  end;
  HideChrome;

  StripCaption;
  SizeCard(W, H);
  ApplyRounding;

  // 降级位图要第一个建（z-order 在底层）。真 Mica 的 layered 设置不建控件，
  // 但必须等所有控件都画完再开 —— 中途改 WS_EX_LAYERED 会让 DWM
  // 逐块重新合成材质，看起来就是「从上往下卡帧」。
  if not RealMica then
    LoadFallbackBg(W, H);

  // TBitmapImage 不做 alpha 混合：真 Mica 路径用色键版（背景被抠成透明），
  // 降级路径用预合成到 Mica 近似色的普通版。
  // 关键是 1:1 绘制：只要缩放，插值就会在「图标色 ↔ 色键色」边界造出
  // #020303 这类过渡色，抠不掉，图标周围就留一圈黑描边。
  LogoPx := ScaleX(56);
  if LogoPx <= 63 then LogoFilePx := 56
  else if LogoPx <= 77 then LogoFilePx := 70
  else if LogoPx <= 98 then LogoFilePx := 84
  else if LogoPx <= 140 then LogoFilePx := 112
  else LogoFilePx := 168;
  LogoPx := LogoFilePx;
  Logo := TBitmapImage.Create(WizardForm);
  Logo.Parent := WizardForm;
  Logo.Left := Pad;
  Logo.Top := ScaleY(26);
  Logo.Width := LogoPx;
  Logo.Height := LogoPx;
  Logo.Stretch := False;
  Logo.Center := False;
  if RealMica then
    LogoPrefix := 'card-logo-key-' + ThemeTag
  else
    LogoPrefix := 'card-logo-' + ThemeTag;
  F := LogoPrefix + IntToStr(LogoFilePx) + '.png';
  ExtractTemporaryFile(F);
  Logo.PngImage.LoadFromFile(ExpandConstant('{tmp}\') + F);

  TextX := Pad + LogoPx + ScaleX(16);
  // 标题 21px（16pt）SemiBold、副标题 13px（10pt）次要色 —— 对着安装窗口的 26 / 12.5 缩小一档。
  LblTitle := MakeLabel(TextX, ScaleY(26), 16, CTitle, True, '文件夹标记');
  LblSub := MakeLabel(TextX, ScaleY(62), 10, CSub, False, '正在准备安装文件…');

  LblState := MakeLabel(Pad, ScaleY(118), 10, CSub, False, '正在解压程序文件…');

  LblPct := MakeLabel(W - Pad - ScaleX(44), ScaleY(118), 10, CSub, False, '0%');
  // 纯数字，用 Segoe UI 的窄字宽，接近 WinUI 排版里的数字。
  LblPct.Font.Name := 'Segoe UI';
  LblPct.AutoSize := False;
  LblPct.Width := ScaleX(44);
  LblPct.Height := ScaleY(18);
  LblPct.Alignment := taRightJustify;

  TrackW := W - Pad * 2;
  BarTrack := MakeBar(Pad, ScaleY(144), TrackW, ScaleY(3), CTrack);
  BarFill := MakeBar(Pad, ScaleY(144), 0, ScaleY(3), CAccent);

  // 所有 GDI 内容都就位了，最后才把窗口切成 layered + colorkey，
  // 让 DWM 一次性合成出完整的 Mica 表面。
  if RealMica then
    ApplyMicaLayer;
end;

procedure CenterCard;
var
  sw, sh: Integer;
begin
  sw := GetSystemMetrics(0);   // SM_CXSCREEN
  sh := GetSystemMetrics(1);   // SM_CYSCREEN
  try
    WizardForm.Left := (sw - WizardForm.Width) div 2;
    // 往上提一点：落在视觉中心而不是几何中心。
    WizardForm.Top := (sh - WizardForm.Height) div 2 - ScaleY(16);
  except
  end;
end;

// 等安装窗口写出「我已经显示出来了」的标记文件。
// 不用按窗口标题找：标题在自绘标题栏的窗口上不总稳定，Inno 的
// FindWindowByWindowName 在这里实测命中不了，靠它判断会把卡片一直挂着。
// 标记文件是安装窗口第一次被激活时写的，写到就算窗口已经上屏了。
function WaitSetupReady(FlagPath: String; TimeoutMs: Integer): Boolean;
var
  Waited: Integer;
begin
  Result := False;
  Waited := 0;
  while Waited < TimeoutMs do
  begin
    if FileExists(FlagPath) then
    begin
      Result := True;
      Exit;
    end;
    Sleep(80);
    Waited := Waited + 80;
  end;
end;

// 每次运行安装包，先把上次可能没删干净的解压目录清掉。
// 正常情况下安装窗口关掉时自己会收；万一它被杀、断电、或者删到一半失败，
// 那两百多兆会一直躺在 %LOCALAPPDATA%\FolderMarker\_setup 里，越积越多。
function InitializeSetup: Boolean;
begin
  try
    DelTree(ExpandConstant('{localappdata}\FolderMarker\_setup'), True, True, True);
  except
  end;
  Result := True;
end;

procedure InitializeWizard;
begin
  Dark := IsDarkTheme;
  LastPct := -1;
  BuildCard;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  // wpWelcome 的 CurPageChanged 早于窗口第一次 Show，这时改位置会被顶回去，
  // 所以这里只负责翻页，等真的进到解压页（窗口已 Show）再定位。
  if CurPageID = wpWelcome then
    AutoAdvance;

  if CurPageID = wpInstalling then
  begin
    HideChrome;
    CenterCard;
    ApplyRounding;
    // Inno 切页会重算窗口样式，layered 可能掉的，再确认一次（幂等）。
    if RealMica then
      ApplyMicaLayer;
  end;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
var
  Pct: Integer;
begin
  if MaxProgress <= 0 then
    Exit;
  Pct := CurProgress * 100 div MaxProgress;
  HideChrome;
  // 每解一个文件都会触发一次进度事件（几百上千次）。layered 窗口每次重绘
  // 都要重新做颜色键 + Mica 合成，逐文件刷就会一卡一卡地闪。
  // 只在百分比真的变了才动控件：最多 101 次重绘。
  if Pct = LastPct then Exit;
  LastPct := Pct;
  try
    BarFill.Width := TrackW * Pct div 100;
    LblPct.Caption := IntToStr(Pct) + '%';
  except
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Exe, FlagPath: String;
begin
  if CurStep = ssPostInstall then
  begin
    Exe := ExpandConstant('{app}\FolderMarker.exe');
    if not FileExists(Exe) then
    begin
      LaunchFailed := True;
      MsgBox('安装文件解压不完整，找不到 FolderMarker.exe。', mbError, MB_OK);
      Exit;
    end;

    // 解压完成，卡片停在 100%，写一句「正在打开安装界面」再交给 WinUI。
    try
      LblState.Caption := '正在打开安装界面…';
      BarFill.Width := TrackW;
      LblPct.Caption := '100%';
      WizardForm.Refresh;
      Sleep(180);
    except
    end;

    // 交接用的标记文件：安装窗口显示出来时写它，卡片读到就退场。
    FlagPath := ExpandConstant('{tmp}\setup-ready.flag');
    DeleteFile(FlagPath);

    // 拉起安装窗口，但**不等它结束**。
    // 以前写的是 ewWaitUntilTerminated + 后面再 Hide，结果卡片一直陪跑到
    // 用户点完「完成」，看起来就像卡死在 100%。等待的事交给标记文件。
    if not Exec(Exe, 'setup --ready="' + FlagPath + '"',
      ExpandConstant('{app}'), SW_SHOW, ewNoWait, ResultCode) then
    begin
      LaunchFailed := True;
      MsgBox('无法启动安装界面。请把 dist 目录里的安装包重新下载一次。', mbError, MB_OK);
      Exit;
    end;

    // 冷启动要四秒上下（.NET + WinAppSDK 初始化），给 12 秒兜底。
    // 就算标记没等到，也照样退场 —— 卡片挂在这儿比早退场更难受。
    WaitSetupReady(FlagPath, 12000);
    Sleep(180);
    try
      WizardForm.Hide;
    except
    end;

    // 这里直接走人。临时目录（两百多兆）由安装窗口在退出时自己删：
    // Inno 在文件还锁着的时候删不掉，等它退出又会把卡片重新挂出来。
  end;
end;
