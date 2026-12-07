using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace SnapTranslate;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // 화면 없이 OCR·번역 경로만 확인하는 자체 점검 모드
        if (args.Length >= 2 && args[0] == "--selftest")
            return SelfTest.Run(args[1]);

        // 창을 화면에 보이지 않게 띄워 그림 파일로 저장하는 모양 점검 모드
        if (args.Length >= 2 && args[0] == "--shot")
            return ShotTest.Run(args[1]);

        // 주어진 글을 여러 모양(크기·색)으로 그려, 엔진마다 어떻게 읽고 어느 것이 골라지는지 적는 점검 모드
        if (args.Length >= 3 && args[0] == "--ocr-probe")
            return SelfTest.RunOcrProbe(args[1], args[2]);

        // PaddleOCR 모델을 내려받고(없을 때만) 여러 언어 인식 방식을 점검하는 모드
        if (args.Length >= 2 && args[0] == "--ocr-test")
            return SelfTest.RunOcrModes(args[1]);

        // 업데이트를 설치하지만 다시 시작하지는 않는 점검 모드(설치 과정 확인용)
        if (args.Length >= 2 && args[0] == "--update-test")
            return SelfTest.RunUpdate(args[1]);

        // 업데이트 직후 새로 띄워진 경우: 이전 프로그램이 완전히 끝날 때까지 기다린다(중복 실행으로 오해하지 않게)
        if (args.Length >= 2 && args[0] == "--after-update" && int.TryParse(args[1], out int oldPid))
        {
            try { Process.GetProcessById(oldPid).WaitForExit(10000); }
            catch (ArgumentException) { /* 이미 끝났다 */ }
        }

        // 처리하지 못한 오류는 기록 파일에 남기고, 어디에 남겼는지 알려 준다(신고할 때 그 파일을 보내면 된다)
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            DebugLog.Crash("화면 스레드", e.Exception);
            MessageBox.Show($"오류가 발생했습니다: {e.Exception.Message}\n\n자세한 내용을 아래 파일에 기록했습니다.\n{DebugLog.FilePath}", AppInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) DebugLog.Crash("작업 스레드", ex);
        };

        // 중복 실행 방지
        using var mutex = new Mutex(true, "SnapTranslate.SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show("SnapTranslate 가 이미 실행 중입니다. 트레이 아이콘을 확인하세요.", "SnapTranslate");
            return 0;
        }

        UpdateService.CleanupOldFiles();
        Application.Run(new TrayContext(afterUpdate: args.Length >= 1 && args[0] == "--after-update"));
        return 0;
    }
}

/// <summary>실행 파일 옆 config.json 에 저장하는 설정</summary>
internal sealed class AppConfig
{
    /// <summary>캡처 단축키. 예: Ctrl+Alt+T, Win+Shift+Z, Ctrl+F9</summary>
    public string Hotkey { get; set; } = "Win+Shift+Q";

    /// <summary>지난번 고른 영역을 다시 찍어 번역하는 단축키. 빈 글이면 쓰지 않는다</summary>
    public string RepeatHotkey { get; set; } = "";

    /// <summary>복사해 둔 글(클립보드)을 번역하는 단축키. 빈 글이면 쓰지 않는다</summary>
    public string ClipboardHotkey { get; set; } = "";

    /// <summary>마지막으로 고른 영역(화면 좌표 "x,y,가로,세로"). 같은 영역 다시 번역에 쓴다</summary>
    public string LastRegion { get; set; } = "";

    /// <summary>번역 결과 언어</summary>
    public string TargetLang { get; set; } = "ko";

    /// <summary>원문이 이미 TargetLang 이면 이 언어로 번역한다</summary>
    public string AltTargetLang { get; set; } = "en";

    /// <summary>
    /// 번역기 우선순위(google / mymemory / gemini). 앞의 것부터 쓰고, 실패하면 다음 것으로 넘어간다.
    /// 칸은 1·2·3순위이고 빈 칸("")은 "사용 안 함"이다. 기본은 Google 번역, MyMemory, Gemini(키를 넣었을 때만 쓰임).
    /// </summary>
    public List<string> TranslateOrder { get; set; } = [Translator.Google, Translator.MyMemory, Translator.Gemini];

    /// <summary>Gemini 번역에 쓰는 사용자 API 키. 비어 있으면 Gemini 를 쓰지 않는다</summary>
    public string GeminiApiKey { get; set; } = "";

    /// <summary>Gemini 모델 이름. 보통 바꿀 일이 없다</summary>
    public string GeminiModel { get; set; } = Translator.DefaultGeminiModel;

    /// <summary>번역한 내용을 실행 파일 옆 history.json 에 남길지(최근 200건). 글 내용이 파일로 남으므로 기본은 끔</summary>
    public bool SaveHistory { get; set; } = false;

    /// <summary>용어집. 한 줄에 "원문=번역" 한 쌍. 여기 적은 낱말은 정한 대로 번역한다</summary>
    public List<string> Glossary { get; set; } = [];

    /// <summary>번역이 끝나면 번역문을 클립보드에 자동 복사</summary>
    public bool CopyTranslation { get; set; } = false;

    /// <summary>true 면 결과 창 하나를 계속 쓰며 내용만 바꾼다. false 면 캡처할 때마다 새 창을 연다</summary>
    public bool ReuseWindow { get; set; } = true;

    /// <summary>
    /// 캡처·번역하는 동안 원래 쓰던 프로그램(게임 등)이 포커스를 잃지 않게 할지.
    /// 켜면 선택 화면과 결과 창이 포커스를 가져가지 않는다(결과 창은 클릭하면 포커스를 받는다).
    /// </summary>
    public bool KeepFocusOnApp { get; set; } = true;

    /// <summary>결과 창에서 Esc 를 누르면 창을 닫을지</summary>
    public bool CloseOnEsc { get; set; } = true;

    /// <summary>멈춤·지연 원인을 찾는 진단 기록을 실행 파일 옆 debug.log 에 남길지(기본은 끔)</summary>
    public bool DebugLog { get; set; } = false;

    /// <summary>프로그램을 시작할 때 Windows 알림으로 단축키 안내를 보일지(기본은 끔)</summary>
    public bool ShowStartupNotice { get; set; } = false;

    /// <summary>프로그램을 시작할 때 새 버전이 있는지 확인할지</summary>
    public bool CheckUpdateOnStart { get; set; } = true;

    /// <summary>원문 언어 기본값. auto 면 자동 감지</summary>
    public string SourceLang { get; set; } = "auto";

    /// <summary>글자 인식 엔진: windows(Windows 내장), paddle(PaddleOCR, 모델 내려받기), gemini(그림을 Gemini 로 보냄)</summary>
    public string OcrEngine { get; set; } = OcrService.EngineWindows;

    /// <summary>여러 언어 읽는 법: best(가장 잘 읽힌 언어 하나), priority(우선순위대로), all(줄마다 가장 잘 읽힌 언어로 모두)</summary>
    public string OcrMode { get; set; } = OcrService.ModeBest;

    /// <summary>원문 언어가 자동 감지일 때 읽을 언어(앞이 우선순위가 높다). 비어 있으면 읽을 수 있는 모든 언어</summary>
    public List<string> OcrLanguages { get; set; } = [];

    /// <summary>결과 창 불투명도(30~100, 100 이 완전 불투명)</summary>
    public int Opacity { get; set; } = 95;

    /// <summary>결과 창 가로 크기(100% 배율 기준 픽셀)</summary>
    public int WindowWidth { get; set; } = 560;

    /// <summary>원문 칸 세로 크기(100% 배율 기준 픽셀)</summary>
    public int OriginalHeight { get; set; } = 100;

    /// <summary>번역 칸 세로 크기(100% 배율 기준 픽셀)</summary>
    public int TranslatedHeight { get; set; } = 170;

    /// <summary>결과 창 위치: Selection(선택 영역 근처) / TopLeft / TopRight / BottomLeft / BottomRight / Custom(직접 지정)</summary>
    public string PositionMode { get; set; } = "Selection";

    /// <summary>PositionMode 가 Custom 일 때 창 왼쪽 위 화면 좌표</summary>
    public int PositionX { get; set; } = 100;
    public int PositionY { get; set; } = 100;

    /// <summary>번역이 끝난 뒤 창이 저절로 닫히는 시간(초). 0 이면 닫지 않는다</summary>
    public int AutoCloseSeconds { get; set; } = 60;

    public double OriginalFontSize { get; set; } = 9.5;
    public double TranslatedFontSize { get; set; } = 12;

    /// <summary>글자 색(#RRGGBB)</summary>
    public string OriginalColor { get; set; } = "#969BA8";
    public string TranslatedColor { get; set; } = "#ECEEF2";

    /// <summary>원문·번역 글꼴</summary>
    public string FontName { get; set; } = "맑은 고딕";

    // 결과 창 색(#RRGGBB)
    public string BackgroundColor { get; set; } = "#1E1F24";   // 창 배경
    public string CardColor { get; set; } = "#2A2C33";         // 원문·번역 칸 배경
    public string AccentColor { get; set; } = "#4F8CFF";       // 칸 제목·복사 버튼·슬라이더
    public string LabelColor { get; set; } = "#969BA8";        // 제목·상태 등 보조 글자
    public string FieldColor { get; set; } = "#363942";        // 언어 목록·버튼 배경
    public string EngineBadgeColor { get; set; } = "#4F8CFF";  // 오른쪽 아래 번역기 이름 표시의 바탕
    public string DragHandleColor { get; set; } = "#FFCC40";   // 왼쪽 위 창 이동 손잡이
    public string SelectionColor { get; set; } = "#00AEFF";    // 영역을 고를 때 드래그 선

    /// <summary>영역을 고를 때 드래그 선의 두께(픽셀)</summary>
    public int SelectionLineWidth { get; set; } = 2;

    /// <summary>영역을 고를 때 화면을 어둡게 하는 정도(%). 0 이면 어둡게 하지 않는다</summary>
    public int SelectionDim { get; set; } = 43;

    /// <summary>번역기 이름 표시의 글자 크기(pt)</summary>
    public double EngineBadgeFontSize { get; set; } = 8.5;

    /// <summary>창 이동 손잡이의 지름(100% 배율 기준 픽셀)</summary>
    public int DragHandleSize { get; set; } = 17;

    /// <summary>설정 창 미리보기용 사본을 만든다</summary>
    public AppConfig Clone() =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;

    /// <summary>모양(크기·글자·색·표시 항목) 값만 other 에서 가져온다</summary>
    public void CopyAppearanceFrom(AppConfig other)
    {
        Opacity = other.Opacity;
        WindowWidth = other.WindowWidth;
        OriginalHeight = other.OriginalHeight;
        TranslatedHeight = other.TranslatedHeight;
        OriginalFontSize = other.OriginalFontSize;
        TranslatedFontSize = other.TranslatedFontSize;
        OriginalColor = other.OriginalColor;
        TranslatedColor = other.TranslatedColor;
        FontName = other.FontName;
        BackgroundColor = other.BackgroundColor;
        CardColor = other.CardColor;
        AccentColor = other.AccentColor;
        LabelColor = other.LabelColor;
        FieldColor = other.FieldColor;
        EngineBadgeColor = other.EngineBadgeColor;
        DragHandleColor = other.DragHandleColor;
        EngineBadgeFontSize = other.EngineBadgeFontSize;
        DragHandleSize = other.DragHandleSize;
        SelectionColor = other.SelectionColor;
        SelectionLineWidth = other.SelectionLineWidth;
        SelectionDim = other.SelectionDim;
        ShowDragHandle = other.ShowDragHandle;
        ShowTitleBar = other.ShowTitleBar;
        ShowLanguageRow = other.ShowLanguageRow;
        ShowBottomBar = other.ShowBottomBar;
        ShowCaptions = other.ShowCaptions;
        ShowOriginal = other.ShowOriginal;
        ShowTranslated = other.ShowTranslated;
        ShowEngine = other.ShowEngine;
    }

    // 원문·번역 칸 말고 나머지 부분을 보일지
    public bool ShowTitleBar { get; set; } = true;
    public bool ShowLanguageRow { get; set; } = true;
    public bool ShowBottomBar { get; set; } = true;
    public bool ShowCaptions { get; set; } = true;

    // 원문 칸·번역 칸을 보일지. 둘 다 끄면 번역 칸은 보인다
    public bool ShowOriginal { get; set; } = true;
    public bool ShowTranslated { get; set; } = true;

    /// <summary>설정 창 오른쪽에 미리보기를 보일지</summary>
    public bool ShowSettingsPreview { get; set; } = true;

    /// <summary>어느 번역기로 번역했는지 결과 창 오른쪽 아래에 보일지</summary>
    public bool ShowEngine { get; set; } = true;

    /// <summary>제목 줄을 숨겼을 때 왼쪽 위에 창 이동 손잡이를 보일지</summary>
    public bool ShowDragHandle { get; set; } = true;

    /// <summary>결과 창 가로와 원문·번역 칸 세로의 최소 크기(100% 배율 기준 픽셀). 작게 쓰고 싶은 경우를 위해 낮게 둔다</summary>
    public const int MinWidth = 120;
    public const int MinPaneHeight = 20;

    /// <summary>값이 허용 범위를 벗어나면 범위 안으로 맞춘다</summary>
    public void Normalize()
    {
        if (!ShowOriginal && !ShowTranslated) ShowTranslated = true;
        TranslateOrder = Translator.NormalizeSlots(TranslateOrder);
        Glossary = (Glossary ?? []).Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        GeminiApiKey = (GeminiApiKey ?? "").Trim();
        if (!OcrService.Engines.Contains(OcrEngine)) OcrEngine = OcrService.EngineWindows;
        if (!OcrService.Modes.Contains(OcrMode)) OcrMode = OcrService.ModeBest;
        OcrLanguages = (OcrLanguages ?? []).Where(code => Theme.Languages.Any(l => l.Code == code)).Distinct().ToList();
        if (string.IsNullOrWhiteSpace(GeminiModel)) GeminiModel = Translator.DefaultGeminiModel;
        AutoCloseSeconds = Math.Clamp(AutoCloseSeconds, 0, 600);
        OriginalFontSize = Math.Clamp(OriginalFontSize, 6, 40);
        TranslatedFontSize = Math.Clamp(TranslatedFontSize, 6, 40);
        Opacity = Math.Clamp(Opacity, 30, 100);
        WindowWidth = Math.Clamp(WindowWidth, MinWidth, 2000);
        OriginalHeight = Math.Clamp(OriginalHeight, MinPaneHeight, 1000);
        TranslatedHeight = Math.Clamp(TranslatedHeight, MinPaneHeight, 1200);
        EngineBadgeFontSize = Math.Clamp(EngineBadgeFontSize, 6, 20);
        DragHandleSize = Math.Clamp(DragHandleSize, 8, 40);
        SelectionLineWidth = Math.Clamp(SelectionLineWidth, 1, 10);
        SelectionDim = Math.Clamp(SelectionDim, 0, 90);
    }

    public void Save()
    {
        Normalize();
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static AppConfig Load(out string? error)
    {
        error = null;
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), JsonOptions);
                if (loaded != null) return loaded;
            }
            else
            {
                // 처음 실행이면 기본값 파일을 만들어 둔다
                var created = new AppConfig();
                File.WriteAllText(FilePath, JsonSerializer.Serialize(created, JsonOptions));
                return created;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        return new AppConfig();
    }
}

/// <summary>전역 단축키(RegisterHotKey)를 받는 숨은 창</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;
    private const int HotkeyId = 1;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event Action? Pressed;
    private bool _registered;
    private const int EscapeId = 2;
    private bool _escapeRegistered;
    private Action? _onEscape;

    // 캡처 단축키 말고 따로 거는 단축키(같은 영역 다시 번역 등). 번호 → 누르면 할 일
    public const int RepeatId = 3;
    public const int ClipboardId = 4;
    private readonly Dictionary<int, Action> _extra = new();

    public HotkeyWindow() => CreateHandle(new CreateParams());

    /// <summary>"Ctrl+Alt+T" 같은 문자열을 등록한다. 실패하면 false</summary>
    public bool Register(string hotkey)
    {
        Unregister();
        if (!TryParse(hotkey, out uint mods, out Keys key)) return false;
        _registered = RegisterHotKey(Handle, HotkeyId, mods | MOD_NOREPEAT, (uint)key);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered) UnregisterHotKey(Handle, HotkeyId);
        _registered = false;
    }

    /// <summary>Esc 를 잠시 전역 단축키로 건다(포커스 없이 떠 있는 선택 화면을 취소할 수 있게)</summary>
    public void RegisterEscape(Action onEscape)
    {
        _onEscape = onEscape;
        _escapeRegistered = RegisterHotKey(Handle, EscapeId, MOD_NOREPEAT, (uint)Keys.Escape);
    }

    public void UnregisterEscape()
    {
        if (_escapeRegistered) UnregisterHotKey(Handle, EscapeId);
        _escapeRegistered = false;
        _onEscape = null;
    }

    /// <summary>
    /// 보조 단축키를 건다. 빈 글이면 해제만 하고 true.
    /// 형식이 틀렸거나 다른 프로그램이 쓰고 있으면 false
    /// </summary>
    public bool RegisterExtra(int id, string hotkey, Action action)
    {
        UnregisterExtra(id);
        if (hotkey.Trim().Length == 0) return true;
        if (!TryParse(hotkey, out uint mods, out Keys key)) return false;
        if (!RegisterHotKey(Handle, id, mods | MOD_NOREPEAT, (uint)key)) return false;
        _extra[id] = action;
        return true;
    }

    public void UnregisterExtra(int id)
    {
        if (_extra.Remove(id)) UnregisterHotKey(Handle, id);
    }

    /// <summary>보조 단축키를 모두 해제한다(설정 창에서 키를 새로 누르는 동안)</summary>
    public void UnregisterAllExtra()
    {
        foreach (int id in _extra.Keys.ToList()) UnregisterExtra(id);
    }

    /// <summary>
    /// 단축키를 "Ctrl+Alt+Shift+Win+키" 순서의 한 가지 글로 바꾼다(같은 조합인지 비교용).
    /// 형식이 틀렸으면 원래 글을 그대로 돌려준다
    /// </summary>
    public static string Canonical(string hotkey)
    {
        if (!TryParse(hotkey, out uint mods, out Keys key)) return hotkey.Trim();
        var parts = new List<string>();
        if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    private static bool TryParse(string text, out uint mods, out Keys key)
    {
        mods = 0;
        key = Keys.None;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win": case "windows": mods |= MOD_WIN; break;
                default:
                    // 숫자 한 글자는 Keys.D0~D9 로 바꾼다
                    string name = raw.Length == 1 && char.IsDigit(raw[0]) ? "D" + raw : raw;
                    if (!Enum.TryParse(name, true, out key)) return false;
                    break;
            }
        }
        return key != Keys.None;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            Pressed?.Invoke();
        else if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == EscapeId)
            _onEscape?.Invoke();
        else if (m.Msg == WM_HOTKEY && _extra.TryGetValue(m.WParam.ToInt32(), out Action? action))
            action();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        UnregisterAllExtra();
        DestroyHandle();
    }
}

/// <summary>트레이 아이콘과 캡처 흐름 전체를 관리한다</summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly AppConfig _config;
    private readonly NotifyIcon _tray;
    private readonly HotkeyWindow _hotkey = new();
    private bool _capturing;
    private bool _settingsOpen;
    private readonly HitchWatcher _hitchWatcher = new();   // 진단 기록이 켜져 있을 때만 동작
    private UpdateResult? _pendingUpdate;  // 시작할 때 찾은 새 버전(알림을 누르면 설치)
    private readonly ToolStripItem _updateItem;
    private ResultForm? _lastResult;  // 가장 최근에 연 결과 창(같은 창 재사용용)
    private readonly ToolStripItem _captureItem;
    private readonly ToolStripItem _repeatItem;
    private readonly ToolStripItem _clipboardItem;

    private Action? _balloonClick;      // 지금 떠 있는 알림을 누르면 할 일(없으면 아무것도 안 함)
    private bool _warned;               // 경고 알림을 띄운 적이 있는지(시작할 때 경고를 다른 알림으로 덮지 않으려고)

    /// <summary>
    /// 트레이 알림을 띄운다. 누르면 할 일은 마지막에 띄운 알림 것 하나만 기억한다
    /// (다른 알림을 눌렀는데 앞 알림의 업데이트·페이지 열기가 실행되지 않게)
    /// </summary>
    private void Notify(int timeout, string title, string text, ToolTipIcon icon, Action? onClick = null)
    {
        _balloonClick = onClick;
        if (icon == ToolTipIcon.Warning) _warned = true;
        _tray.ShowBalloonTip(timeout, title, text, icon);
    }

    public TrayContext(bool afterUpdate = false)
    {
        _config = AppConfig.Load(out string? configError);
        _config.Normalize();
        DebugLog.SetEnabled(_config.DebugLog, _config);
        DebugLog.Write("프로그램 시작");
        if (configError != null) DebugLog.Write("config.json 읽기 실패, 기본값 사용: " + configError);

        var menu = new ContextMenuStrip();
        _captureItem = menu.Items.Add($"영역 캡처 번역 ({_config.Hotkey})", null, (_, _) => StartCapture());
        _repeatItem = menu.Items.Add("같은 영역 다시 번역", null, (_, _) => RepeatCapture());
        _clipboardItem = menu.Items.Add("복사한 글 번역", null, (_, _) => TranslateClipboard());
        menu.Items.Add("번역 기록…", null, (_, _) => OpenHistory());
        menu.Items.Add("설정…", null, (_, _) => OpenSettings());
        _updateItem = menu.Items.Add("업데이트 확인", null, (_, _) => CheckUpdateFromMenu());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = Theme.LoadAppIcon(SystemInformation.SmallIconSize),
            Text = $"SnapTranslate ({_config.Hotkey})",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => StartCapture();

        _hotkey.Pressed += StartCapture;
        if (configError != null)
            Notify(5000, "SnapTranslate", "config.json 을 읽지 못해 기본값으로 실행합니다: " + configError, ToolTipIcon.Warning);
        else if (!RegisterHotkeyLogged())
            Notify(5000, "SnapTranslate", $"단축키 {_config.Hotkey} 등록 실패. 다른 프로그램이 쓰고 있거나 형식이 잘못됐습니다. config.json 의 Hotkey 를 바꾸세요.", ToolTipIcon.Warning);
        else if (_config.ShowStartupNotice)
            // 시작 안내는 설정에서 켠 경우에만 보인다. 위의 실패 경고는 설정과 관계없이 항상 보인다
            Notify(2500, "SnapTranslate", $"{_config.Hotkey} 를 누르고 마우스로 영역을 끌어 선택하세요.", ToolTipIcon.Info);

        if (configError != null) _hotkey.Register(_config.Hotkey);
        RegisterExtraHotkeys();

        _tray.BalloonTipClicked += (_, _) =>
        {
            Action? click = _balloonClick;
            _balloonClick = null;
            click?.Invoke();
        };
        if (afterUpdate)
        {
            // 시작할 때 경고를 띄웠으면 그 경고를 덮지 않게 바뀐 점 알림은 띄우지 않는다
            if (!_warned && AppInfo.RepoUrl.Length > 0) ShowReleaseNotesNotice();
        }
        else if (_config.CheckUpdateOnStart && AppInfo.Repo.Length > 0) CheckUpdateOnStart();
    }

    /// <summary>업데이트로 다시 시작했으면 무엇이 바뀌었는지 볼 수 있게 알려 준다</summary>
    private void ShowReleaseNotesNotice()
    {
        string url = $"{AppInfo.RepoUrl}/releases/tag/v{AppInfo.VersionText}";
        Notify(8000, "SnapTranslate", $"{AppInfo.VersionText} 버전으로 업데이트했습니다. 이 알림을 누르면 바뀐 점을 봅니다.", ToolTipIcon.Info, () =>
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { DebugLog.Error("바뀐 점 열기", ex); }
        });
    }

    /// <summary>보조 단축키를 건다. 실패한 것이 있으면 알림으로 알려 준다</summary>
    private void RegisterExtraHotkeys()
    {
        var failed = new List<string>();
        if (!_hotkey.RegisterExtra(HotkeyWindow.RepeatId, _config.RepeatHotkey, RepeatCapture))
            failed.Add(_config.RepeatHotkey);
        if (!_hotkey.RegisterExtra(HotkeyWindow.ClipboardId, _config.ClipboardHotkey, TranslateClipboard))
            failed.Add(_config.ClipboardHotkey);
        UpdateMenuTexts();
        foreach (string hotkey in failed) DebugLog.Write($"보조 단축키 {hotkey} 등록 실패");
        if (failed.Count > 0)
            Notify(5000, "SnapTranslate", $"단축키 {string.Join(", ", failed)} 등록 실패. 설정에서 다른 조합을 고르세요.", ToolTipIcon.Warning);
    }

    /// <summary>트레이 메뉴 글에 단축키를 같이 보인다</summary>
    private void UpdateMenuTexts()
    {
        _captureItem.Text = $"영역 캡처 번역 ({_config.Hotkey})";
        _repeatItem.Text = "같은 영역 다시 번역" + (_config.RepeatHotkey.Length > 0 ? $" ({_config.RepeatHotkey})" : "");
        _clipboardItem.Text = "복사한 글 번역" + (_config.ClipboardHotkey.Length > 0 ? $" ({_config.ClipboardHotkey})" : "");
        _tray.Text = $"SnapTranslate ({_config.Hotkey})";
    }

    private bool RegisterHotkeyLogged()
    {
        bool ok = _hotkey.Register(_config.Hotkey);
        DebugLog.Write($"단축키 {_config.Hotkey} 등록 {(ok ? "성공" : "실패")}");
        return ok;
    }

    private HistoryForm? _history;

    /// <summary>번역 기록 창을 띄운다(이미 떠 있으면 앞으로 가져온다)</summary>
    private void OpenHistory()
    {
        if (_history is { IsDisposed: false })
        {
            if (_history.WindowState == FormWindowState.Minimized) _history.WindowState = FormWindowState.Normal;
            _history.Activate();
            return;
        }
        _history = new HistoryForm();
        _history.Show();
    }

    /// <summary>시작할 때 한 번 새 버전을 확인하고, 있으면 트레이 알림으로 알려 준다(없거나 실패하면 조용히 넘어간다)</summary>
    private async void CheckUpdateOnStart()
    {
        UpdateResult result = await UpdateService.CheckAsync();
        DebugLog.Write($"시작 시 업데이트 확인: {result.Message} (최신 {result.LatestVersion})");
        if (!result.Available) return;
        _pendingUpdate = result;
        _updateItem.Text = $"업데이트 ({result.LatestVersion})…";
        // 새 버전 알림을 누르면 업데이트할지 묻고 설치한다
        Notify(8000, "SnapTranslate", result.Message + " 이 알림을 누르면 업데이트합니다.", ToolTipIcon.Info, async () =>
        {
            if (_pendingUpdate is not { } update) return;
            _pendingUpdate = null;
            await UpdateService.RunInteractiveAsync(null, update, _ => { });
        });
    }

    /// <summary>트레이 메뉴의 "업데이트 확인": 새 버전이 있으면 설치할지 묻고, 없으면 결과만 알려 준다</summary>
    private async void CheckUpdateFromMenu()
    {
        UpdateResult result = await UpdateService.CheckAsync();
        if (result.Available)
            await UpdateService.RunInteractiveAsync(null, result, _ => { });
        else
            MessageBox.Show($"{result.Message}\n(현재 {AppInfo.VersionText})", AppInfo.Name);
    }

    /// <summary>설정 창을 띄운다. 저장하면 단축키·투명도가 재시작 없이 바로 적용된다</summary>
    private void OpenSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        // 설정 창에서 단축키를 새로 누를 때 기존 단축키가 캡처를 띄우지 않게 잠시 해제한다
        _hotkey.Unregister();
        _hotkey.UnregisterAllExtra();
        try
        {
            using var dialog = new SettingsForm(_config, _hotkey.Register);
            if (dialog.ShowDialog() == DialogResult.OK)
            {
                DebugLog.Write("설정 저장");
                foreach (var form in Application.OpenForms.OfType<ResultForm>().ToList())
                {
                    form.ApplyOpacity();
                    form.ApplyLayout();
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("설정 저장 실패: " + ex.Message, "SnapTranslate");
        }
        finally
        {
            // 취소했거나 실패했으면 원래 단축키를 다시 건다
            if (!_hotkey.Register(_config.Hotkey))
                Notify(5000, "SnapTranslate", $"단축키 {_config.Hotkey} 등록 실패. 설정에서 다른 단축키를 고르세요.", ToolTipIcon.Warning);
            RegisterExtraHotkeys();
            _settingsOpen = false;
        }
    }

    private async void StartCapture()
    {
        if (_capturing || _settingsOpen) return;
        _capturing = true;
        try
        {
            DebugLog.Write($"=== 단축키 (v{AppInfo.VersionText}) 맨 앞 창: {DebugLog.Foreground()}");
            _hitchWatcher.Start();
            var timer = Stopwatch.StartNew();

            // 전체 가상 화면(모든 모니터)을 먼저 찍고, 그 그림 위에서 영역을 고르게 한다
            Rectangle screen = SystemInformation.VirtualScreen;
            using var shot = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(shot))
                g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
            DebugLog.Write($"화면 찍기 {screen.Width}x{screen.Height} {timer.ElapsedMilliseconds}ms");

            Rectangle selection;
            timer.Restart();
            using (var overlay = new OverlayForm(shot, screen, _config.KeepFocusOnApp,
                       Theme.ParseColor(_config.SelectionColor, Color.FromArgb(0, 174, 255)), _config.SelectionLineWidth, _config.SelectionDim))
            {
                DebugLog.Write($"선택 화면 준비 {timer.ElapsedMilliseconds}ms");
                // 포커스를 가져오지 않는 모드에서는 선택 화면이 키를 받지 못하므로, 선택하는 동안만 Esc 를 전역 단축키로 건다
                if (_config.KeepFocusOnApp) _hotkey.RegisterEscape(overlay.Cancel);
                Rectangle? picked;
                try { picked = await overlay.PickAsync(); }
                finally { _hotkey.UnregisterEscape(); }
                DebugLog.Write($"선택 끝 영역={(picked is { } r ? $"{r.Width}x{r.Height}" : "취소")} 맨 앞 창: {DebugLog.Foreground()}");
                if (picked == null) return;
                selection = picked.Value;
            }
            if (selection.Width < 5 || selection.Height < 5) return;
            _hitchWatcher.Start();   // 선택에 걸린 시간은 빼고, 선택이 끝난 시점부터 다시 감시한다

            // 잘라 낸 그림은 결과 창이 가져간다(원문 언어를 바꾸면 다시 인식해야 하므로)
            var crop = shot.Clone(selection, shot.PixelFormat);
            var anchor = new Rectangle(selection.X + screen.X, selection.Y + screen.Y, selection.Width, selection.Height);
            RememberRegion(anchor);
            ShowResult(crop, anchor);
        }
        catch (Exception ex)
        {
            DebugLog.Error("캡처", ex);
            MessageBox.Show("캡처 실패: " + ex.Message, "SnapTranslate");
        }
        finally
        {
            _capturing = false;
        }
    }

    /// <summary>
    /// 지난번 고른 영역을 선택 화면 없이 다시 찍어 번역한다(게임 자막·대화창처럼 같은 자리를 계속 볼 때).
    /// 고른 적이 없거나 그 영역이 지금 화면 밖이면 영역부터 고르게 한다.
    /// </summary>
    private async void RepeatCapture()
    {
        if (_capturing || _settingsOpen) return;
        if (!TryParseRegion(_config.LastRegion, out Rectangle region))
        {
            StartCapture();
            return;
        }
        region.Intersect(SystemInformation.VirtualScreen);
        if (region.Width < 5 || region.Height < 5)
        {
            StartCapture();
            return;
        }

        _capturing = true;
        try
        {
            DebugLog.Write($"=== 같은 영역 다시 번역 {region.Width}x{region.Height} 맨 앞 창: {DebugLog.Foreground()}");
            _hitchWatcher.Start();

            // 결과 창이 그 자리를 덮고 있으면 잠깐 투명하게 해서 결과 창이 같이 찍히지 않게 한다
            var covering = Application.OpenForms.OfType<ResultForm>()
                .Where(form => form.Visible && form.Bounds.IntersectsWith(region)).ToList();
            var opacity = covering.Select(form => form.Opacity).ToList();
            var crop = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
            try
            {
                foreach (var form in covering) form.Opacity = 0;
                if (covering.Count > 0) await Task.Delay(80);   // 화면에 반영될 때까지 잠깐 기다린다
                using var g = Graphics.FromImage(crop);
                g.CopyFromScreen(region.Location, Point.Empty, region.Size);
            }
            catch
            {
                crop.Dispose();
                throw;
            }
            finally
            {
                for (int i = 0; i < covering.Count; i++)
                    if (!covering[i].IsDisposed) covering[i].Opacity = opacity[i];
            }
            ShowResult(crop, region);
        }
        catch (Exception ex)
        {
            DebugLog.Error("같은 영역 다시 번역", ex);
            MessageBox.Show("캡처 실패: " + ex.Message, "SnapTranslate");
        }
        finally
        {
            _capturing = false;
        }
    }

    // 클립보드 글이 너무 길면 번역기가 거절하거나 오래 걸리므로 앞부분만 번역한다
    private const int MaxClipboardChars = 5000;

    /// <summary>복사해 둔 글(클립보드)을 번역해 결과 창에 보인다. 창은 마우스 근처에 뜬다</summary>
    private void TranslateClipboard()
    {
        if (_capturing || _settingsOpen) return;
        string text = "";
        try
        {
            if (Clipboard.ContainsText()) text = Clipboard.GetText();
        }
        catch (Exception ex)
        {
            // 다른 프로그램이 클립보드를 잡고 있으면 읽지 못할 수 있다
            DebugLog.Error("클립보드 읽기", ex);
        }
        text = text.Trim();
        if (text.Length == 0)
        {
            Notify(3000, "SnapTranslate", "복사한 글이 없습니다. 번역할 글을 먼저 복사(Ctrl+C)하세요.", ToolTipIcon.Info);
            return;
        }
        if (text.Length > MaxClipboardChars) text = text[..MaxClipboardChars];
        DebugLog.Write($"=== 복사한 글 번역 글자수={text.Length}");

        var anchor = new Rectangle(Cursor.Position, new Size(1, 1));
        if (_config.ReuseWindow && _lastResult is { IsDisposed: false })
        {
            _lastResult.LoadText(text, anchor);
            return;
        }
        var result = new ResultForm(_config, anchor, null, OpenSettings);
        _lastResult = result;
        result.LoadText(text, anchor);
    }

    /// <summary>잘라 낸 그림을 결과 창에 넣어 인식·번역을 시작한다. 그림은 결과 창이 가져간다</summary>
    private void ShowResult(Bitmap crop, Rectangle anchor)
    {
        // "같은 창에 계속 표시" 설정이면 열려 있는 결과 창에 새 캡처를 넣는다
        if (_config.ReuseWindow && _lastResult is { IsDisposed: false })
        {
            DebugLog.Write("결과 창 재사용");
            _lastResult.LoadCapture(crop, anchor);
            return;
        }

        var timer = Stopwatch.StartNew();
        var result = new ResultForm(_config, anchor, crop, OpenSettings);
        _lastResult = result;
        result.Show();
        if (!_config.KeepFocusOnApp) result.Activate();
        DebugLog.Write($"결과 창 새로 만들어 표시 {timer.ElapsedMilliseconds}ms 맨 앞 창: {DebugLog.Foreground()}");
        result.Start();
    }

    /// <summary>고른 영역을 기억해 둔다(다시 실행해도 같은 영역 다시 번역을 쓸 수 있게 설정 파일에 저장)</summary>
    private void RememberRegion(Rectangle region)
    {
        string text = $"{region.X},{region.Y},{region.Width},{region.Height}";
        if (_config.LastRegion == text) return;
        _config.LastRegion = text;
        try
        {
            _config.Save();
        }
        catch (Exception ex)
        {
            DebugLog.Error("영역 저장", ex);   // 저장하지 못해도 이번 실행 동안은 기억한다
        }
    }

    private static bool TryParseRegion(string text, out Rectangle region)
    {
        region = Rectangle.Empty;
        string[] parts = text.Split(',');
        if (parts.Length != 4) return false;
        var values = new int[4];
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i].Trim(), out values[i])) return false;
        if (values[2] <= 0 || values[3] <= 0) return false;
        region = new Rectangle(values[0], values[1], values[2], values[3]);
        return true;
    }

    protected override void ExitThreadCore()
    {
        _hitchWatcher.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _hotkey.Dispose();
        base.ExitThreadCore();
    }
}

/// <summary>설정 창과 결과 창을 투명하게 띄워 그림으로 저장한다(배치·색 확인용, 설정 파일은 건드리지 않는다)</summary>
internal static class ShotTest
{
    public static int Run(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var config = new AppConfig { Glossary = ["Aerith=에어리스", "Mana Potion=마나 물약", "Cloud=클라우드"] };

            // 미리보기를 숨긴 설정 창(창이 메뉴·항목 너비로 줄어드는지 확인)
            var narrowConfig = new AppConfig { ShowSettingsPreview = false };
            using (var settings = new SettingsForm(narrowConfig, _ => true) { Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
            {
                settings.Show();
                Application.DoEvents();
                Save(settings, Path.Combine(directory, "settings-no-preview.png"));
            }

            // 영역 고르기 화면(가짜 화면 그림 위에 안내 문구·크기 표시가 어떻게 보이는지)
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            using (var fake = new Bitmap(virtualScreen.Width, virtualScreen.Height))
            {
                using (var g = Graphics.FromImage(fake))
                {
                    g.Clear(Color.FromArgb(70, 110, 150));
                    using var font = new Font(Theme.FontName, 28);
                    for (int y = 40; y < fake.Height; y += 90)
                        g.DrawString("The quick brown fox jumps over the lazy dog. 設定を保存しました。", font, Brushes.White, 40, y);
                }
                using var overlay = new OverlayForm(fake, virtualScreen, false, Color.FromArgb(0, 174, 255), 2, 43);
                Rectangle monitor = overlay.MonitorArea;
                using (var hint = overlay.RenderForTest(Rectangle.Empty, false))
                    hint.Save(Path.Combine(directory, "overlay-hint.png"));
                var pick = new Rectangle(monitor.Left + 200, monitor.Top + 210, 520, 70);
                using (var drag = overlay.RenderForTest(pick, true))
                    drag.Save(Path.Combine(directory, "overlay-drag.png"));
            }

            // 번역 기록 창(예시 기록으로 모양만 확인. 실제 기록 파일은 건드리지 않는다)
            var sampleHistory = new List<HistoryEntry>
            {
                new(new DateTime(2026, 1, 2, 21, 14, 0), "Autosave is enabled. Your progress will be saved automatically.", "자동 저장이 켜져 있습니다. 진행 상황이 자동으로 저장됩니다.", "en", "ko", Translator.Google),
                new(new DateTime(2026, 1, 2, 21, 12, 0), "設定を保存しました。ゲームを続けますか?", "설정을 저장했습니다. 게임을 계속하시겠습니까?", "ja", "ko", Translator.Gemini),
                new(new DateTime(2026, 1, 2, 21, 9, 0), "Mana Potion x3", "마나 물약 x3", "en", "ko", Translator.MyMemory),
            };
            using (var history = new HistoryForm(sampleHistory) { Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
            {
                history.Show();
                Application.DoEvents();
                Save(history, Path.Combine(directory, "history.png"));
            }

            using (var settings = new SettingsForm(config, _ => true) { Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
            {
                settings.Show();
                Application.DoEvents();
                // 분류(왼쪽 메뉴)마다 한 장씩 저장한다
                for (int page = 0; page < settings.PageCount; page++)
                {
                    settings.SelectPage(page);
                    Application.DoEvents();
                    Save(settings, Path.Combine(directory, $"settings-{page}.png"));
                    // 긴 페이지는 맨 아래도 한 장 남긴다(아래쪽 항목과 여백 확인)
                    settings.ScrollPageToEnd();
                    Application.DoEvents();
                    Save(settings, Path.Combine(directory, $"settings-{page}-end.png"));
                }
            }

            // 포커스 유지 모드: 결과 창을 띄우고 숨겼다 다시 띄워도 맨 앞 창이 바뀌지 않는지 확인한다
            {
                var lines = new List<string> { "띄우기 전: " + DebugLog.ForegroundNow() };
                var timer = Stopwatch.StartNew();
                using var probe = new ResultForm(new AppConfig { KeepFocusOnApp = true }, new Rectangle(100, 100, 50, 20), null, () => { }, preview: false) { TestOffscreen = true };
                probe.Show();
                Application.DoEvents();
                lines.Add($"처음 띄운 뒤({timer.ElapsedMilliseconds}ms): " + DebugLog.ForegroundNow());
                probe.Hide();
                Application.DoEvents();
                timer.Restart();
                probe.Show();
                Application.DoEvents();
                lines.Add($"숨겼다 다시 띄운 뒤({timer.ElapsedMilliseconds}ms): " + DebugLog.ForegroundNow());
                File.WriteAllLines(Path.Combine(directory, "focus.txt"), lines);
            }

            // 문서(README)에 넣을 화면 그림: 설정 창과 번역 결과 창
            using (var settings = new SettingsForm(config, _ => true) { Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
            {
                settings.Show();
                Application.DoEvents();
                Save(settings, Path.Combine(directory, "doc-settings.png"), clientOnly: true);
            }
            using (var sample = new ResultForm(config, new Rectangle(100, 100, 50, 20), null, () => { }, preview: false) { Opacity = 0 })
            {
                sample.Show();
                Application.DoEvents();
                sample.SetTexts(
                    "Autosave is enabled. Your progress will be saved automatically when you reach a checkpoint.",
                    "자동 저장이 켜져 있습니다. 체크포인트에 도달하면 진행 상황이 자동으로 저장됩니다.",
                    "영어(감지) → 한국어");
                Application.DoEvents();
                Save(sample, Path.Combine(directory, "doc-result.png"));
            }

            // 줄을 숨긴 상태도 확인한다
            var compact = new AppConfig { ShowTitleBar = false, ShowLanguageRow = false, ShowBottomBar = false, ShowCaptions = false };
            var translatedOnly = new AppConfig { ShowOriginal = false };
            var originalOnly = new AppConfig { ShowTranslated = false, ShowBottomBar = false };
            // 최소 크기 근처의 아주 작은 창
            var tiny = new AppConfig { WindowWidth = 160, OriginalHeight = 20, TranslatedHeight = 40, ShowTitleBar = false, ShowLanguageRow = false, ShowBottomBar = false, ShowCaptions = false };
            foreach (var (name, cfg) in new[] { ("result.png", config), ("result-compact.png", compact), ("result-translated-only.png", translatedOnly), ("result-original-only.png", originalOnly), ("result-tiny.png", tiny) })
            {
                // 겹쳐 놓은 컨트롤까지 실제와 같게 찍으려고, 투명하게 만들지 않고 화면 밖에 띄워 창 내용을 그대로 받아 온다
                using var result = new ResultForm(cfg, new Rectangle(100, 100, 50, 20), null, () => { }, preview: false) { TestOffscreen = true };
                // 점검 도중 창이 저절로 닫히면 어디서 닫았는지 남긴다
                result.FormClosed += (_, _) => File.WriteAllText(Path.Combine(directory, "closed-" + name + ".txt"), Environment.StackTrace);
                result.Show();
                Application.DoEvents();

                // 글 길이와 창 크기를 여러 번 바꿔 스크롤 막대 전환·크기 변경 경로에서 예외가 없는지 본다
                string longText = string.Join("\r\n", Enumerable.Range(1, 40).Select(i => $"Line {i}: the quick brown fox jumps over the lazy dog."));
                Size normal = result.Size;
                foreach (string text in new[] { longText, "short", longText, "" })
                {
                    result.SetTexts(text, text);
                    Application.DoEvents();
                    foreach (Size size in new[] { new Size(420, 300), new Size(900, 700), new Size(300, 200), normal })
                    {
                        result.Size = size;
                        Application.DoEvents();
                    }
                }
                result.SetTexts(longText, "짧은 번역");
                Application.DoEvents();
                SaveComposed(result, Path.Combine(directory, name));
            }
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString());
            return 1;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    /// <summary>
    /// 창을 화면에 합성된 모습 그대로 저장한다(겹친 컨트롤의 앞뒤 순서가 실제와 같다).
    /// DrawToBitmap 은 겹친 컨트롤을 실제와 다른 순서로 그릴 수 있어, 겹침을 확인할 때는 이쪽을 쓴다.
    /// </summary>
    private static void SaveComposed(Form form, string path)
    {
        using var bitmap = new Bitmap(form.Width, form.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            IntPtr dc = g.GetHdc();
            try { PrintWindow(form.Handle, dc, 2 /*PW_RENDERFULLCONTENT*/); }
            finally { g.ReleaseHdc(dc); }
        }
        bitmap.Save(path, ImageFormat.Png);
    }

    /// <param name="clientOnly">true 면 제목 표시줄·테두리를 빼고 창 안쪽만 저장한다</param>
    private static void Save(Form form, string path, bool clientOnly = false)
    {
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
        if (!clientOnly)
        {
            bitmap.Save(path, ImageFormat.Png);
            return;
        }
        // 창 왼쪽 위에서 안쪽 영역까지의 거리만큼 잘라 낸다
        Point origin = form.PointToScreen(Point.Empty);
        var client = new Rectangle(origin.X - form.Left, origin.Y - form.Top, form.ClientSize.Width, form.ClientSize.Height);
        client.Intersect(new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        using Bitmap cropped = bitmap.Clone(client, bitmap.PixelFormat);
        cropped.Save(path, ImageFormat.Png);
    }
}

/// <summary>글자를 그린 그림으로 OCR → 번역 경로를 화면 없이 점검한다</summary>
internal static class SelfTest
{
    /// <summary>글을 크기·색을 바꿔 가며 그려 엔진별 인식 결과와 최종 선택을 파일에 적는다(짧은 글·작은 글자에서 감지가 틀리는 경우 확인)</summary>
    public static int RunOcrProbe(string text, string outputPath)
    {
        var log = new List<string>();
        try
        {
            var styles = new (string Name, string Font, float Size, Color Fore, Color Back, int Pad)[]
            {
                ("큰 글자·흰 바탕", "Segoe UI", 16, Color.Black, Color.White, 20),
                ("보통 글자·흰 바탕·딱 맞게 자름", "Segoe UI", 11, Color.Black, Color.White, 3),
                ("작은 글자·흰 바탕·딱 맞게 자름", "Segoe UI", 8, Color.Black, Color.White, 3),
                ("보통 글자·어두운 바탕", "Segoe UI", 11, Color.White, Color.FromArgb(24, 26, 32), 6),
                ("작은 글자·어두운 바탕", "Arial", 8, Color.FromArgb(220, 220, 220), Color.FromArgb(24, 26, 32), 4),
                ("굵은 글자·색 바탕", "Tahoma", 10, Color.FromArgb(255, 230, 120), Color.FromArgb(60, 40, 30), 5),
            };
            foreach (var (name, fontName, size, fore, back, pad) in styles)
            {
                using var font = new Font(fontName, size);
                Size measured = TextRenderer.MeasureText(text, font);
                using var image = new Bitmap(measured.Width + pad * 2, measured.Height + pad * 2);
                using (var g = Graphics.FromImage(image))
                using (var brush = new SolidBrush(fore))
                {
                    g.Clear(back);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    g.DrawString(text, font, brush, pad, pad);
                }
                OcrOutput chosen = Task.Run(() => OcrService.RecognizeAsync(image, [])).GetAwaiter().GetResult();
                log.Add($"== {name} ({image.Width}x{image.Height}) → 선택 {chosen.Language}: [{chosen.Text}]");
                foreach (string line in Task.Run(() => OcrService.DescribeAsync(image)).GetAwaiter().GetResult())
                    log.Add("   " + line);
            }
            File.WriteAllLines(outputPath, log);
            return 0;
        }
        catch (Exception ex)
        {
            log.Add("실패: " + ex);
            File.WriteAllLines(outputPath, log);
            return 1;
        }
    }

    /// <summary>새 버전을 확인해 내려받고 파일을 바꾸는 데까지 진행하고(다시 시작은 안 함) 과정을 파일에 적는다</summary>
    public static int RunUpdate(string outputPath)
    {
        var log = new List<string> { $"시작 버전: {AppInfo.VersionText}", $"런타임 포함 배포본: {AppInfo.IsSelfContained}" };
        try
        {
            UpdateResult update = Task.Run(UpdateService.CheckAsync).GetAwaiter().GetResult();
            log.Add($"확인: {update.Message} / 내려받기: {update.DownloadUrl}");
            if (update.Available)
            {
                Task.Run(() => UpdateService.InstallAsync(update, null)).GetAwaiter().GetResult();
                log.Add("설치 완료");
            }
            File.WriteAllLines(outputPath, log);
            return 0;
        }
        catch (Exception ex)
        {
            log.Add("실패: " + ex);
            File.WriteAllLines(outputPath, log);
            return 1;
        }
    }

    /// <summary>
    /// 글자 인식 엔진·여러 언어 방식 점검. 한 그림에 여러 언어 줄을 그려 각 방식이 무엇을 읽는지 적는다.
    /// PaddleOCR 모델이 없으면 먼저 내려받는다.
    /// </summary>
    public static int RunOcrModes(string outputPath)
    {
        var log = new List<string>();
        try
        {
            var timer = Stopwatch.StartNew();
            bool had = OcrModels.IsInstalled;
            if (!had)
                Task.Run(() => OcrModels.DownloadAsync(null, CancellationToken.None)).GetAwaiter().GetResult();
            log.Add($"PaddleOCR 모델: {(had ? "이미 있음" : $"내려받음 {timer.ElapsedMilliseconds}ms")}, 설치됨={OcrModels.IsInstalled}");

            var lines = new (string Font, string Text)[]
            {
                ("Yu Gothic UI", "設定を保存しました。ゲームを続けますか？"),
                ("Segoe UI", "Получен предмет: зелье маны"),
                ("Malgun Gothic", "아이템을 획득했습니다"),
                ("Segoe UI", "Press any key to continue"),
            };
            using var mixed = new Bitmap(760, 40 + lines.Length * 44);
            using (var g = Graphics.FromImage(mixed))
            {
                g.Clear(Color.FromArgb(24, 28, 40));
                for (int i = 0; i < lines.Length; i++)
                {
                    using var font = new Font(lines[i].Font, 15);
                    g.DrawString(lines[i].Text, font, Brushes.White, 16, 16 + i * 44);
                }
            }
            using var english = new Bitmap(760, 70);
            using (var g = Graphics.FromImage(english))
            using (var font = new Font("Segoe UI", 15))
            {
                g.Clear(Color.White);
                g.DrawString("Settings saved. Continue the game?", font, Brushes.Black, 16, 16);
            }

            void Try(string name, Bitmap image, string[] languages, string engine, string mode)
            {
                var sw = Stopwatch.StartNew();
                var settings = OcrSettings.Default with { Engine = engine, Mode = mode };
                OcrOutput output = Task.Run(() => OcrService.RecognizeAsync(image, languages, settings)).GetAwaiter().GetResult();
                log.Add($"== {name} [{engine}/{mode}/{string.Join(",", languages)}] {sw.ElapsedMilliseconds}ms 엔진={output.Language}{(output.Note.Length > 0 ? " 알림=" + output.Note : "")}");
                log.Add("   " + output.Text.Replace("\r\n", " / "));
            }

            Try("섞인 화면", mixed, [], OcrService.EngineWindows, OcrService.ModeBest);
            Try("섞인 화면", mixed, [], OcrService.EngineWindows, OcrService.ModeAll);
            Try("섞인 화면", mixed, [], OcrService.EnginePaddle, OcrService.ModeBest);
            Try("섞인 화면", mixed, [], OcrService.EnginePaddle, OcrService.ModeAll);
            Try("섞인 화면", mixed, [], OcrService.EnginePaddle, OcrService.ModeAll);   // 두 번째는 모델을 다시 읽지 않아 빠른지
            Thread.Sleep(3000);   // 쉬었다가 읽어도 느려지지 않는지(절전 코어로 밀려나지 않는지)
            Try("쉰 뒤 섞인 화면", mixed, [], OcrService.EnginePaddle, OcrService.ModeAll);
            Try("섞인 화면", mixed, ["ja", "ru", "ko"], OcrService.EnginePaddle, OcrService.ModePriority);
            Try("섞인 화면", mixed, ["ko", "ja"], OcrService.EnginePaddle, OcrService.ModePriority);
            Try("영어", english, ["ja", "en"], OcrService.EngineWindows, OcrService.ModePriority);
            Try("영어", english, ["ja", "en"], OcrService.EnginePaddle, OcrService.ModePriority);
            Try("영어", english, ["ko"], OcrService.EnginePaddle, OcrService.ModeBest);
            Try("키 없는 Gemini", english, [], OcrService.EngineGemini, OcrService.ModeBest);
            File.WriteAllLines(outputPath, log);
            return 0;
        }
        catch (Exception ex)
        {
            log.Add("실패: " + ex);
            File.WriteAllLines(outputPath, log);
            return 1;
        }
    }

    public static int Run(string outputPath)
    {
        try
        {
            using var bmp = new Bitmap(900, 140);
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Segoe UI", 16))
            {
                g.Clear(Color.White);
                g.DrawString("The quick brown fox jumps over the lazy dog.", font, Brushes.Black, 20, 20);
                g.DrawString("Press the hotkey and drag to select a region.", font, Brushes.Black, 20, 60);
            }

            var config = new AppConfig();
            // UI 스레드 동기화 컨텍스트와 얽히지 않게 작업 스레드에서 돌린다
            OcrOutput ocr = Task.Run(() => OcrService.RecognizeAsync(bmp, [])).GetAwaiter().GetResult();
            // 번역 요청은 여기 한 번만 보낸다(점검을 여러 번 돌려도 번역 서버 사용량 제한에 걸리지 않게)
            string translatedLine;
            bool translateOk = true;
            try
            {
                var options = TranslateOptions.From(config);
                var t = Task.Run(() => Translator.TranslateAsync(ocr.Text, config.SourceLang, config.TargetLang, config.AltTargetLang, options)).GetAwaiter().GetResult();
                translatedLine = $"번역기: {Translator.EngineName(t.Engine)}\r\n감지 언어: {t.SourceLang}\r\n번역: {t.Text}";
            }
            catch (Exception ex)
            {
                translateOk = false;
                translatedLine = "번역 실패: " + ex.Message;
            }
            UpdateResult update = Task.Run(UpdateService.CheckAsync).GetAwaiter().GetResult();

            // 한글 그림은 한국어 엔진이, 영문 그림은 영어 엔진이 골라지는지(자동 감지) 확인한다
            using var korean = new Bitmap(900, 80);
            using (var g = Graphics.FromImage(korean))
            using (var font = new Font("Malgun Gothic", 16))
            {
                g.Clear(Color.White);
                g.DrawString("자동 저장이 켜져 있습니다. 진행 상황이 저장됩니다.", font, Brushes.Black, 20, 20);
            }
            OcrOutput koreanOcr = Task.Run(() => OcrService.RecognizeAsync(korean, [])).GetAwaiter().GetResult();

            // 다른 문자의 글도 맞는 엔진이 골라지는지 본다(해당 OCR 언어가 설치된 PC 에서만 의미가 있다)
            var samples = new (string Name, string Font, string Text)[]
            {
                ("일본어", "Yu Gothic UI", "設定を保存しました。ゲームを続けますか?"),
                ("중국어(번체)", "Microsoft JhengHei UI", "設定已儲存。您要繼續遊戲嗎?"),
                ("중국어(간체)", "Microsoft YaHei UI", "设置已保存。您要继续游戏吗?"),
                ("러시아어", "Segoe UI", "Настройки сохранены. Продолжить игру?"),
                ("러시아어 한 단어", "Segoe UI", "обманет"),
                ("베트남어", "Segoe UI", "Cài đặt đã được lưu. Bạn có muốn tiếp tục trò chơi không?"),
                ("필리핀어", "Segoe UI", "Nai-save na ang mga setting. Gusto mo bang ituloy ang laro?"),
            };
            var detectLines = new List<string>();
            foreach (var (name, fontName, text) in samples)
            {
                using var image = new Bitmap(1100, 80);
                using (var g = Graphics.FromImage(image))
                using (var font = new Font(fontName, 16))
                {
                    g.Clear(Color.White);
                    g.DrawString(text, font, Brushes.Black, 20, 20);
                }
                OcrOutput found = Task.Run(() => OcrService.RecognizeAsync(image, [])).GetAwaiter().GetResult();
                detectLines.Add($"{name} 그림 → 엔진 {found.Language}: {found.Text}");
            }

            // 용어집: 긴 낱말 먼저, 대소문자 무시, 잘못된 줄은 버림
            var glossary = Translator.ParseGlossary(["Mana=마나", "mana potion=마나 물약", "잘못된 줄", "=빈원문", "Aerith = 에어리스"]);
            string glossaryLine = $"용어집 {glossary.Count}개: " + Translator.ApplyGlossary("Aerith drinks a Mana Potion. MANA is full.", glossary);

            // 진단 기록: 꺼져 있으면 파일이 생기지 않고, 켜면 머리말·줄·오류가 적히는지
            string logLine;
            {
                DebugLog.SetEnabled(false, config);
                DebugLog.Clear(config);
                DebugLog.Write("꺼진 상태에서 쓴 줄");
                bool quiet = !DebugLog.Exists && DebugLog.Foreground().Length == 0;
                DebugLog.SetEnabled(true, config);
                DebugLog.Write("켠 상태에서 쓴 줄");
                DebugLog.Error("점검", new InvalidOperationException("점검용 오류"));
                string written = DebugLog.ReadAll();
                DebugLog.SetEnabled(false, config);
                DebugLog.Clear(config);
                logLine = $"진단 기록: 꺼짐일 때 파일 없음={quiet}, 머리말={written.Contains("진단 기록 시작")}, " +
                          $"줄={written.Contains("켠 상태에서 쓴 줄")}, 오류={written.Contains("점검용 오류")}, " +
                          $"키 노출 없음={!written.Contains("GeminiApiKey")}, 지운 뒤 파일 없음={!DebugLog.Exists}";
            }

            // 읽어 주기: 한국어·영어·일본어 음성으로 소리를 만들 수 있는지(재생은 하지 않는다)
            string speechLine = "읽기 음성: " + string.Join(", ", new[] { "ko", "en", "ja" }.Select(lang =>
            {
                long bytes = Task.Run(() => Speech.SynthesizeLengthAsync("테스트 test", lang)).GetAwaiter().GetResult();
                return bytes < 0 ? $"{lang}=음성 없음" : $"{lang}={bytes}바이트";
            }));

            File.WriteAllText(outputPath,
                glossaryLine + "\r\n" + logLine + "\r\n" + speechLine + "\r\n" +
                $"버전: {AppInfo.VersionText}\r\n업데이트 확인: {update.Message} (최신 {update.LatestVersion})\r\n" +
                $"읽을 수 있는 언어: {string.Join(", ", OcrService.InstalledLanguageNames())}\r\n" +
                $"한글 그림 → 엔진 {koreanOcr.Language}: {koreanOcr.Text}\r\n" +
                string.Join("\r\n", detectLines) + "\r\n" +
                $"OCR 언어: {ocr.Language}\r\nOCR 결과: {ocr.Text}\r\n{translatedLine}\r\n");
            return translateOk ? 0 : 2;   // 2 = 번역만 실패(글자 인식 등 나머지는 통과)
        }
        catch (Exception ex)
        {
            File.WriteAllText(outputPath, "실패: " + ex);
            return 1;
        }
    }
}
