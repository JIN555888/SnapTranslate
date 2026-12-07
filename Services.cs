using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Media.SpeechSynthesis;

namespace SnapTranslate;

internal readonly record struct TranslateOutput(string Text, string SourceLang, string TargetLang, string Engine = "");

internal readonly record struct OcrOutput(string Text, string Language, string Note = "");

/// <summary>한 줄의 글과 그 자리(원래 그림 기준 픽셀)</summary>
internal readonly record struct OcrLine(RectangleF Box, string Text);

/// <summary>글자 인식 설정: 어느 엔진으로, 여러 언어를 어떻게 읽을지</summary>
internal sealed record OcrSettings(string Engine, string Mode, string GeminiApiKey, string GeminiModel)
{
    public static readonly OcrSettings Default = new(OcrService.EngineWindows, OcrService.ModeBest, "", Translator.DefaultGeminiModel);

    public static OcrSettings From(AppConfig config) =>
        new(config.OcrEngine, config.OcrMode, config.GeminiApiKey, config.GeminiModel);

    // 기록에 찍더라도 API 키가 남지 않게 엔진·방식만 보인다
    public override string ToString() => $"{Engine}/{Mode}";
}

/// <summary>
/// 화면 글자 인식. Windows 내장 OCR(Windows.Media.Ocr)이 기본이고,
/// PaddleOCR(PC 안에서 처리, 모델 내려받기)·Gemini(그림을 Google 로 보냄)를 고를 수 있다.
/// 여러 언어는 "가장 잘 읽힌 언어 하나" / "우선순위대로" / "줄마다 가장 잘 읽힌 언어로 모두" 중 하나로 읽는다.
/// </summary>
internal static class OcrService
{
    public const string EngineWindows = "windows";
    public const string EnginePaddle = "paddle";
    public const string EngineGemini = "gemini";
    public static readonly string[] Engines = [EngineWindows, EnginePaddle, EngineGemini];

    public const string ModeBest = "best";
    public const string ModePriority = "priority";
    public const string ModeAll = "all";
    public static readonly string[] Modes = [ModeBest, ModePriority, ModeAll];

    /// <summary>
    /// 그림의 글자를 읽는다. languages 는 읽을 언어를 우선순위대로 적은 것(비어 있으면 읽을 수 있는 모든 언어).
    /// 고른 엔진을 쓸 수 없으면(모델·키 없음, 실패) Windows 인식으로 대신 읽고 Note 에 그 사실을 적는다.
    /// </summary>
    public static async Task<OcrOutput> RecognizeAsync(Bitmap source, string[] languages, OcrSettings? settings = null)
    {
        // 호출자(결과 창)는 기다리는 사이 새 캡처가 오면 그림을 버리거나, 같은 그림을 UI 스레드에서 다시 읽는다.
        // 다른 스레드에서 같은 GDI+ 그림을 읽지 않도록 첫 await 전에 이 호출만 쓰는 사본을 만든다
        using var own = new Bitmap(source);
        return await RecognizeOwnedAsync(own, languages, settings ?? OcrSettings.Default);
    }

    private static async Task<OcrOutput> RecognizeOwnedAsync(Bitmap source, string[] languages, OcrSettings settings)
    {
        string note = "";

        if (settings.Engine == EngineGemini)
        {
            if (settings.GeminiApiKey.Trim().Length == 0)
                note = "Gemini 키 없음 → Windows 인식";
            else
            {
                try
                {
                    string text = await Translator.GeminiReadImageAsync(source, languages, settings.GeminiApiKey, settings.GeminiModel);
                    return new OcrOutput(text, "gemini");
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    DebugLog.Error("Gemini 글자 인식", ex);
                    note = "Gemini 인식 실패 → Windows 인식";
                }
            }
        }

        bool paddle = settings.Engine == EnginePaddle;
        if (paddle && !OcrModels.IsInstalled)
        {
            paddle = false;
            note = "PaddleOCR 모델 없음 → Windows 인식";
        }
        if (paddle)
        {
            try
            {
                return await RecognizeLocalAsync(source, languages, settings.Mode, true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 모델 파일이 깨졌거나 실행 파일을 못 읽는 등 PaddleOCR 자체의 실패는 Windows 인식으로 넘긴다
                DebugLog.Error("PaddleOCR 글자 인식", ex);
                note = "PaddleOCR 실패 → Windows 인식";
            }
        }
        // 다른 엔진으로 읽으려던 언어를 Windows 가 못 읽으면, 다른 언어 엔진으로 엉뚱하게 읽지 않고 빈 결과를 낸다
        if (note.Length > 0 && languages.Length > 0 && !languages.Any(CanRead))
            return new OcrOutput("", "", $"{note} · Windows 에 {string.Join(", ", languages.Select(Theme.LangName))} OCR 없음");
        var output = await RecognizeLocalAsync(source, languages, settings.Mode, false);
        return output with { Note = note };
    }

    /// <summary>읽는 수단 하나: Windows 언어 엔진 하나, 또는 PaddleOCR 모델 하나</summary>
    private sealed class Reader(string name, string[] tags, Func<Task<List<OcrLine>>> read)
    {
        public string Name { get; } = name;
        /// <summary>이 수단이 읽는 언어(점수를 매길 때 이 중 가장 잘 맞는 언어로 본다)</summary>
        public string[] Tags { get; } = tags;
        private Task<List<OcrLine>>? _lines;
        /// <summary>한 번만 읽고 결과를 다시 쓴다(우선순위 모드에서 같은 모델을 여러 언어가 같이 쓰므로)</summary>
        public Task<List<OcrLine>> ReadAsync() => _lines ??= read();
    }

    private static async Task<OcrOutput> RecognizeLocalAsync(Bitmap source, string[] languages, string mode, bool paddle)
    {
        // Windows 엔진은 키운 그림을 읽으므로 자리를 원래 그림 기준으로 되돌린다
        using var scaled = Upscale(source);
        double factor = (double)scaled.Width / source.Width;
        SoftwareBitmap? software = null;
        try
        {
            async Task<SoftwareBitmap> Software() => software ??= await ToSoftwareBitmapAsync(scaled);

            Reader WindowsReader(OcrEngine engine) => new(engine.RecognizerLanguage.LanguageTag, [engine.RecognizerLanguage.LanguageTag],
                async () => WindowsLines(await engine.RecognizeAsync(await Software()), engine.RecognizerLanguage.LanguageTag, factor));

            var (readers, pairs) = CreateReaders(languages, paddle, source, WindowsReader);
            if (readers.Count == 0)
                throw new InvalidOperationException("사용할 수 있는 Windows OCR 언어가 없습니다. Windows 설정 > 시간 및 언어 > 언어에서 언어 팩(광학 문자 인식)을 설치하세요.");

            // 언어를 하나만 골랐으면(결과 창에서 원문 언어를 직접 고른 경우 등) 그 언어로만 읽는다
            if (readers.Count == 1)
            {
                var only = readers[0];
                var lines = await only.ReadAsync();
                string tag = BestTag(only, Join(lines));
                return new OcrOutput(BuildText(lines, IsCjkNoSpace(tag)), only.Name);
            }
            return mode switch
            {
                ModeAll => await ReadAllAsync(readers),
                ModePriority when pairs.Count > 0 => await ReadByPriorityAsync(readers, pairs),
                _ => await ReadBestAsync(readers),
            };
        }
        finally
        {
            software?.Dispose();
        }
    }

    /// <summary>
    /// 읽는 수단 목록과, 우선순위 모드에서 차례로 확인할 (수단, 언어) 쌍을 만든다.
    /// languages 가 비어 있으면 읽을 수 있는 모든 언어를 쓴다(우선순위 없음).
    /// </summary>
    private static (List<Reader> Readers, List<(Reader Reader, string Tag)> Pairs) CreateReaders(
        string[] languages, bool paddle, Bitmap source, Func<OcrEngine, Reader> windows)
    {
        var readers = new List<Reader>();
        var pairs = new List<(Reader, string)>();
        Reader? paddleMain = null, paddleCyrillic = null;

        Reader Keep(Reader reader)
        {
            if (!readers.Contains(reader)) readers.Add(reader);
            return reader;
        }
        Reader? WindowsFor(Language? language)
        {
            if (language == null) return null;
            var found = readers.FirstOrDefault(r => r.Name == language.LanguageTag);
            if (found != null) return found;
            var engine = OcrEngine.TryCreateFromLanguage(language);
            return engine == null ? null : Keep(windows(engine));
        }
        Reader PaddleFor(Script script) => script == Script.Cyrillic
            ? Keep(paddleCyrillic ??= new Reader("paddle-cyrillic", ["ru", "en"], () => PaddleOcr.ReadAsync(source, true)))
            : Keep(paddleMain ??= new Reader("paddle", ["en", "ja", "zh"], () => PaddleOcr.ReadAsync(source, false)));

        if (languages.Length == 0)
        {
            if (paddle)
            {
                PaddleFor(Script.Latin);
                PaddleFor(Script.Cyrillic);
            }
            // 점수가 같을 때 앞쪽이 이기므로 영어를 맨 앞에 둔다(알파벳 글은 영어 엔진이 기본).
            // PaddleOCR 을 쓰면 PaddleOCR 이 읽지 못하는 문자(한글·태국 문자 등)의 Windows 엔진만 더한다
            foreach (var language in OcrEngine.AvailableRecognizerLanguages.OrderBy(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                if (paddle && PaddleReads(ScriptOf(language.LanguageTag))) continue;
                WindowsFor(language);
            }
        }
        else
        {
            foreach (string want in languages)
            {
                Script script = ScriptOf(want);
                Reader? reader = paddle && PaddleReads(script)
                    ? PaddleFor(script)
                    : WindowsFor(FindLanguage(want) ?? (script == Script.Latin ? FindLanguage("en") : null));
                if (reader != null) pairs.Add((reader, want));
            }
        }

        if (readers.Count == 0)
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine != null) Keep(windows(engine));
        }
        return (readers, pairs);
    }

    /// <summary>PaddleOCR 모델로 읽는 문자인지(한글·태국 문자는 못 읽는다)</summary>
    private static bool PaddleReads(Script script) =>
        script is Script.Latin or Script.Japanese or Script.Chinese or Script.Cyrillic;

    /// <summary>모든 수단으로 읽어 보고, "그 언어의 문자가 가장 많이 나온" 결과 하나를 고른다</summary>
    private static async Task<OcrOutput> ReadBestAsync(List<Reader> readers)
    {
        // 예: 일본어 글을 영어 엔진으로 읽으면 엉뚱한 알파벳이 조금 나오고, 일본어 엔진으로 읽으면 가나·한자가 많이 나온다
        OcrOutput? best = null;
        double bestScore = 0;
        foreach (var reader in readers)
        {
            var lines = await reader.ReadAsync();
            string tag = BestTag(reader, Join(lines));
            string text = BuildText(lines, IsCjkNoSpace(tag));
            if (text.Length == 0) continue;
            double score = Score(text, tag);
            DebugLog.Write($"  엔진 {reader.Name} 점수 {score:0.0} 글자수 {text.Length}");
            if (best == null || score > bestScore)
            {
                best = new OcrOutput(text, reader.Name);
                bestScore = score;
            }
        }
        return best ?? new OcrOutput("", readers[0].Name);
    }

    /// <summary>
    /// 우선순위가 높은 언어부터 읽어, 그 언어의 글이 확실히 나오면 바로 그 결과를 쓴다(뒤 언어는 읽지 않아 빠르다).
    /// 어느 언어도 확실하지 않으면 읽어 본 것 중 가장 잘 읽힌 것을 쓴다.
    /// </summary>
    private static async Task<OcrOutput> ReadByPriorityAsync(List<Reader> readers, List<(Reader Reader, string Tag)> pairs)
    {
        foreach (var (reader, tag) in pairs)
        {
            var lines = await reader.ReadAsync();
            string text = BuildText(lines, IsCjkNoSpace(tag));
            bool sure = IsConfident(text, tag);
            DebugLog.Write($"  우선순위 {tag}({reader.Name}) {(sure ? "맞음" : "아님")} 글자수 {text.Length}");
            if (sure) return new OcrOutput(text, reader.Name);
        }
        return await ReadBestAsync(readers);
    }

    /// <summary>
    /// 모든 수단으로 읽고, 같은 자리의 줄끼리 묶어 줄마다 가장 잘 읽힌 수단의 글을 고른다.
    /// 한 화면에 여러 언어가 섞여 있을 때(예: 일본어 대사 + 러시아어 아이템 이름) 모두 뽑아낸다.
    /// </summary>
    private static async Task<OcrOutput> ReadAllAsync(List<Reader> readers)
    {
        var all = new List<(int Reader, OcrLine Line)>();
        for (int i = 0; i < readers.Count; i++)
            foreach (var line in await readers[i].ReadAsync())
                all.Add((i, line));
        if (all.Count == 0) return new OcrOutput("", readers[0].Name);

        // 세로로 절반 넘게 겹치고 가로로도 겹치는 줄은 같은 자리로 묶는다(이어지는 것끼리도 한 묶음)
        var group = Enumerable.Range(0, all.Count).ToArray();
        int Root(int i) => group[i] == i ? i : group[i] = Root(group[i]);
        for (int a = 0; a < all.Count; a++)
            for (int b = a + 1; b < all.Count; b++)
                if (SamePlace(all[a].Line.Box, all[b].Line.Box)) group[Root(a)] = Root(b);

        var chosen = new List<(OcrLine Line, string Reader, string Tag)>();
        foreach (var cluster in Enumerable.Range(0, all.Count).GroupBy(Root))
        {
            // 묶음 안에서 수단마다 그 수단이 읽은 줄을 왼쪽부터 이어 붙여 점수를 매긴다. 점수가 같으면 앞 수단(우선순위)이 이긴다
            (double Score, int Letters, int Reader, string Text, string Tag, RectangleF Box)? best = null;
            foreach (var byReader in cluster.Select(i => all[i]).GroupBy(x => x.Reader).OrderBy(g => g.Key))
            {
                var lines = byReader.Select(x => x.Line).OrderBy(l => l.Box.Left).ToList();
                Reader reader = readers[byReader.Key];
                string tag = BestTag(reader, Join(lines));
                string text = string.Join(IsCjkNoSpace(tag) ? "" : " ", lines.Select(l => l.Text));
                double score = Score(text, tag);
                int letters = text.Count(char.IsLetterOrDigit);
                RectangleF box = lines.Select(l => l.Box).Aggregate(RectangleF.Union);
                if (best == null || score > best.Value.Score || (score == best.Value.Score && letters > best.Value.Letters))
                    best = (score, letters, byReader.Key, text, tag, box);
            }
            if (best is { } b && b.Letters > 0)
                chosen.Add((new OcrLine(b.Box, b.Text), readers[b.Reader].Name, b.Tag));
        }

        var ordered = chosen.OrderBy(c => c.Line.Box.Top).ThenBy(c => c.Line.Box.Left).ToList();
        var used = ordered.Select(c => c.Reader).Distinct().ToList();
        DebugLog.Write($"  모두 추출: 줄 {ordered.Count}개, 쓴 엔진 {string.Join("+", used)}");
        bool noSpace = ordered.Count > 0 && ordered.All(c => IsCjkNoSpace(c.Tag));
        return new OcrOutput(BuildText(ordered.Select(c => c.Line).ToList(), noSpace), string.Join("+", used));
    }

    private static bool SamePlace(RectangleF a, RectangleF b)
    {
        float vertical = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        float horizontal = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        return horizontal > 0 && vertical > Math.Min(a.Height, b.Height) * 0.5f;
    }

    private static string Join(List<OcrLine> lines) => string.Concat(lines.Select(l => l.Text));

    /// <summary>수단이 읽는 언어 중 이 글에 가장 잘 맞는 언어(같으면 앞의 것)</summary>
    private static string BestTag(Reader reader, string text) =>
        reader.Tags.Length == 1 ? reader.Tags[0] : reader.Tags.OrderByDescending(tag => Score(text, tag)).First();

    /// <summary>진단용: 설치된 엔진마다 읽은 글과 점수를 돌려준다(어느 엔진이 왜 골라졌는지 확인)</summary>
    public static async Task<List<string>> DescribeAsync(Bitmap source)
    {
        using var scaled = Upscale(source);
        double factor = (double)scaled.Width / source.Width;
        using var software = await ToSoftwareBitmapAsync(scaled);
        var lines = new List<string>();
        foreach (var language in OcrEngine.AvailableRecognizerLanguages.OrderBy(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            var engine = OcrEngine.TryCreateFromLanguage(language);
            if (engine == null) continue;
            string tag = language.LanguageTag;
            string text = BuildText(WindowsLines(await engine.RecognizeAsync(software), tag, factor), IsCjkNoSpace(tag));
            lines.Add($"{tag,-11} 점수 {Score(text, tag),5:0.0}  [{text}]");
        }
        return lines;
    }

    /// <summary>Windows 에 설치돼 있어 글자를 읽을 수 있는 언어 이름들</summary>
    public static string[] InstalledLanguageNames() =>
        OcrEngine.AvailableRecognizerLanguages.Select(l => l.DisplayName).ToArray();

    /// <summary>해당 언어의 OCR 이 Windows 에 설치돼 있는지</summary>
    public static bool IsAvailable(string language) => FindLanguage(language) != null;

    /// <summary>그 언어의 글을 읽을 수 있는지(전용 엔진이 없어도 알파벳을 쓰는 언어는 영어 엔진으로 읽는다)</summary>
    public static bool CanRead(string language) =>
        IsAvailable(language) || (ScriptOf(language) == Script.Latin && IsAvailable("en"));

    /// <summary>고른 엔진으로 그 언어의 글을 읽을 수 있는지</summary>
    public static bool CanRead(string language, OcrSettings settings) =>
        (settings.Engine == EngineGemini && settings.GeminiApiKey.Trim().Length > 0) ||
        (settings.Engine == EnginePaddle && PaddleReads(ScriptOf(language)) && OcrModels.IsInstalled) ||
        CanRead(language);

    private static Language? FindLanguage(string want)
    {
        // 번역 언어 코드와 OCR 언어 태그가 다른 것(중국어·필리핀어)을 맞춘다
        if (want.Equals("zh-CN", StringComparison.OrdinalIgnoreCase)) want = "zh-Hans";
        else if (want.Equals("zh-TW", StringComparison.OrdinalIgnoreCase)) want = "zh-Hant";
        else if (want.Equals("tl", StringComparison.OrdinalIgnoreCase)) want = "fil";
        // "en" 으로 적어도 설치된 "en-US" 를 찾도록 앞부분으로 맞춘다
        return OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l =>
            l.LanguageTag.Equals(want, StringComparison.OrdinalIgnoreCase) ||
            l.LanguageTag.StartsWith(want + "-", StringComparison.OrdinalIgnoreCase));
    }

    private enum Script { Latin, Hangul, Japanese, Chinese, Cyrillic, Thai }

    /// <summary>언어 태그(코드)가 쓰는 문자 종류</summary>
    private static Script ScriptOf(string tag)
    {
        string lang = tag.Split('-')[0].ToLowerInvariant();
        return lang switch
        {
            "ko" => Script.Hangul,
            "ja" => Script.Japanese,
            "zh" => Script.Chinese,
            "ru" or "uk" or "bg" or "be" or "mk" or "kk" => Script.Cyrillic,
            "th" => Script.Thai,
            _ => Script.Latin,
        };
    }

    /// <summary>글자 종류별 개수</summary>
    private readonly record struct Counts(int Hangul, int Kana, int Han, int Cyrillic, int Thai, int Latin, int Vietnamese)
    {
        public int Letters => Hangul + Kana + Han + Cyrillic + Thai + Latin;
    }

    private static Counts Count(string text)
    {
        int hangul = 0, kana = 0, han = 0, cyrillic = 0, thai = 0, latin = 0, vietnamese = 0;
        foreach (char c in text)
        {
            if (c is >= '가' and <= '힣' or >= 'ㄱ' and <= 'ㆎ') hangul++;
            else if (c is >= '぀' and <= 'ヿ') kana++;
            else if (c is >= '一' and <= '鿿') han++;
            else if (c is >= 'Ѐ' and <= 'ӿ') cyrillic++;
            else if (c is >= '฀' and <= '๿') thai++;
            else if (char.IsLetter(c) && (c < 'ɐ' || c is >= 'Ḁ' and <= 'ỿ'))
            {
                latin++;
                // 베트남어에만 주로 쓰이는 글자(성조 붙은 모음, đ ơ ư ă)
                if (c is >= 'Ạ' and <= 'ỹ' or 'đ' or 'Đ' or 'ơ' or 'Ơ' or 'ư' or 'Ư' or 'ă' or 'Ă') vietnamese++;
            }
        }
        return new Counts(hangul, kana, han, cyrillic, thai, latin, vietnamese);
    }

    /// <summary>
    /// 인식 결과가 그 엔진의 언어다운 정도. 그 언어의 문자 수를 세되,
    /// 알파벳이 아닌 문자에는 가중치를 준다(다른 문자를 영어 엔진으로 읽어 나온 엉뚱한 알파벳에 지지 않게).
    /// </summary>
    private static double Score(string text, string tag)
    {
        var n = Count(text);
        const double weight = 1.5;
        switch (ScriptOf(tag))
        {
            case Script.Hangul: return n.Hangul * weight;
            // 가나가 충분히 섞여 있으면 일본어, 한자 위주면 중국어 쪽이 이기게 한다.
            // 중국어 글을 일본어 엔진으로 읽으면 한자 몇 개가 가나로 잘못 읽히므로(실측: 12자 중 1자), 가나가 조금 있는 것만으로는 일본어로 보지 않는다
            case Script.Japanese:
                bool enoughKana = n.Kana + n.Han > 0 && (double)n.Kana / (n.Kana + n.Han) >= 0.15;
                return enoughKana ? (n.Kana + n.Han) * weight + 0.5 : n.Han * weight - 0.5;
            case Script.Chinese: return n.Han * weight;
            case Script.Cyrillic: return n.Cyrillic * weight;
            case Script.Thai: return n.Thai * weight;
            default:
                // 베트남어 엔진은 베트남어 글자가 실제로 있을 때만 영어 엔진보다 앞선다
                bool isVietnamese = tag.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
                return n.Latin + (isVietnamese ? n.Vietnamese * 0.5 : 0);
        }
    }

    /// <summary>
    /// 우선순위 모드: 글이 그 언어의 글이라고 볼 만한지. 그 언어 문자가 2자 이상이고,
    /// 알파벳 언어는 글자의 60% 이상, 그 밖의 언어는 다른 비알파벳 문자의 60% 이상이면서 알파벳의 절반 이상이어야 한다
    /// (게임 화면의 HP·Lv 같은 영어 낱말은 섞여도 되지만, 다른 문자를 잘못 읽어 나온 알파벳 덩어리는 걸러 낸다)
    /// </summary>
    private static bool IsConfident(string text, string tag)
    {
        var n = Count(text);
        Script script = ScriptOf(tag);
        int own = script switch
        {
            Script.Hangul => n.Hangul,
            Script.Japanese => n.Kana + n.Han,
            Script.Chinese => n.Han,
            Script.Cyrillic => n.Cyrillic,
            Script.Thai => n.Thai,
            _ => n.Latin,
        };
        if (own < 2) return false;
        if (script == Script.Latin) return own >= n.Letters * 0.6;
        return own >= (n.Letters - n.Latin) * 0.6 && own * 2 >= n.Latin;
    }

    private static bool IsCjkNoSpace(string tag) =>
        tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ||
        tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows 인식 결과를 줄 목록으로 바꾼다. 자리는 키우기 전 그림 기준으로 되돌린다</summary>
    private static List<OcrLine> WindowsLines(OcrResult result, string tag, double factor)
    {
        var lines = new List<OcrLine>();
        bool noSpace = IsCjkNoSpace(tag);
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0) continue;
            string text = line.Text.Trim();
            // 일본어·중국어 엔진은 글자마다 공백을 넣으므로 한자·가나 사이 공백을 없앤다
            if (noSpace) text = Regex.Replace(text, @"(?<=[぀-ヿ一-鿿　-〿]) (?=[぀-ヿ一-鿿　-〿])", "");
            if (text.Length == 0) continue;
            double left = line.Words.Min(w => w.BoundingRect.Left), right = line.Words.Max(w => w.BoundingRect.Right);
            double top = line.Words.Min(w => w.BoundingRect.Top), bottom = line.Words.Max(w => w.BoundingRect.Bottom);
            lines.Add(new OcrLine(RectangleF.FromLTRB(
                (float)(left / factor), (float)(top / factor), (float)(right / factor), (float)(bottom / factor)), text));
        }
        return lines;
    }

    /// <summary>줄 간격을 보고 같은 문단의 줄은 이어 붙이고, 간격이 넓으면 문단을 나눈다</summary>
    private static string BuildText(List<OcrLine> lines, bool noSpace)
    {
        var sb = new StringBuilder();
        double prevBottom = double.NaN;
        foreach (var line in lines)
        {
            if (sb.Length > 0)
            {
                bool newParagraph = !double.IsNaN(prevBottom) && line.Box.Top - prevBottom > line.Box.Height * 0.7;
                sb.Append(newParagraph ? "\r\n" : noSpace ? "" : " ");
            }
            sb.Append(line.Text);
            prevBottom = line.Box.Bottom;
        }
        return sb.ToString();
    }

    /// <summary>작은 글자는 인식률이 떨어지므로 키워서 넘긴다</summary>
    private static Bitmap Upscale(Bitmap source)
    {
        int max = (int)OcrEngine.MaxImageDimension;
        double factor = source.Height < 60 ? 3 : Math.Max(source.Width, source.Height) < 2000 ? 2 : 1;
        factor = Math.Min(factor, (double)max / Math.Max(source.Width, source.Height));
        if (factor <= 0) factor = 1;

        int width = Math.Max(1, (int)(source.Width * factor));
        int height = Math.Max(1, (int)(source.Height * factor));
        var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(scaled);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(source, new Rectangle(0, 0, width, height),
            new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
        return scaled;
    }

    private static async Task<SoftwareBitmap> ToSoftwareBitmapAsync(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        stream.Position = 0;
        var decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }
}

/// <summary>
/// 번역문 읽어 주기. Windows 에 들어 있는 음성(설정 → 시간 및 언어 → 음성)으로 소리를 만들어 재생한다.
/// 한 번에 하나만 읽는다. 새로 읽으면 앞의 것은 멈춘다.
/// </summary>
internal static class Speech
{
    private static System.Media.SoundPlayer? _player;
    private static MemoryStream? _audio;
    private static int _generation;   // 소리를 만드는 사이에 다시 누르면 앞의 것은 버린다
    private static object? _owner;    // 지금 읽고 있는 결과 창

    /// <summary>언어 코드("ko", "zh-CN" 등)에 맞는 음성. 지역까지 같은 것을 먼저, 없으면 언어만 같은 것</summary>
    private static VoiceInformation? FindVoice(string language)
    {
        string primary = language.Split('-')[0];
        var voices = SpeechSynthesizer.AllVoices;
        return voices.FirstOrDefault(v => v.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
            ?? voices.FirstOrDefault(v => v.Language.Split('-')[0].Equals(primary, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>글을 읽기 시작한다. 그 언어의 음성이 없으면 false</summary>
    public static async Task<bool> SpeakAsync(string text, string language, object owner)
    {
        Stop();
        _owner = owner;
        int generation = ++_generation;
        VoiceInformation? voice = FindVoice(language);
        if (voice == null) return false;

        using var synthesizer = new SpeechSynthesizer { Voice = voice };
        using SpeechSynthesisStream stream = await synthesizer.SynthesizeTextToStreamAsync(text);
        var audio = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(audio);
        if (generation != _generation)
        {
            audio.Dispose();
            return true;
        }
        audio.Position = 0;
        _audio = audio;
        _player = new System.Media.SoundPlayer(audio);
        _player.Play();   // 기다리지 않고 재생한다
        return true;
    }

    /// <summary>점검용(--selftest): 소리를 만들기만 하고 재생하지 않는다. 만든 소리의 바이트 수(음성이 없으면 -1)</summary>
    internal static async Task<long> SynthesizeLengthAsync(string text, string language)
    {
        VoiceInformation? voice = FindVoice(language);
        if (voice == null) return -1;
        using var synthesizer = new SpeechSynthesizer { Voice = voice };
        using SpeechSynthesisStream stream = await synthesizer.SynthesizeTextToStreamAsync(text);
        return (long)stream.Size;
    }

    /// <summary>owner 창이 읽던 것이면 멈춘다(다른 창이 읽는 것은 그대로 둔다)</summary>
    public static void StopFor(object owner)
    {
        if (ReferenceEquals(_owner, owner)) Stop();
    }

    /// <summary>읽던 것을 멈춘다</summary>
    public static void Stop()
    {
        _owner = null;
        _generation++;
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        _audio?.Dispose();
        _audio = null;
    }
}
