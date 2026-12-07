using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using RapidOcrNet;
using SkiaSharp;

namespace SnapTranslate;

/// <summary>
/// PaddleOCR 모델 파일. 설정에서 PaddleOCR 을 고르고 "모델 내려받기"를 누르면 프로그램 폴더의 ocr-models 에 받는다.
/// 받은 파일은 정해 둔 SHA-256 과 같을 때만 쓴다(중간에 바뀐 파일을 쓰지 않게).
/// </summary>
internal static class OcrModels
{
    private const string BaseUrl = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/";

    public readonly record struct ModelFile(string Name, string Path, string Sha256);

    // 글자 위치 찾기(det), 글자 방향(cls), 중국어·일본어·알파벳 읽기(rec), 러시아어 등 키릴 문자 읽기(eslav)
    public static readonly ModelFile Detector = new("PP-OCRv6_det_small.onnx", "onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx", "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f");
    public static readonly ModelFile Classifier = new("ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx", "onnx/PP-OCRv5/cls/ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx", "54379ae5174d026780215fc748a7f31910dee36818e63d49e17dc598ecc82df7");
    public static readonly ModelFile Recognizer = new("PP-OCRv6_rec_small.onnx", "onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx", "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884");
    public static readonly ModelFile Keys = new("ppocrv6_dict.txt", "paddle/PP-OCRv6/rec/PP-OCRv6_rec_small/ppocrv6_dict.txt", "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d");
    public static readonly ModelFile CyrillicRecognizer = new("eslav_PP-OCRv5_rec_mobile.onnx", "onnx/PP-OCRv5/rec/eslav_PP-OCRv5_rec_mobile.onnx", "08705d6721849b1347d26187f15a5e362c431963a2a62bfff4feac578c489aab");
    public static readonly ModelFile CyrillicKeys = new("ppocrv5_eslav_dict.txt", "paddle/PP-OCRv5/rec/eslav_PP-OCRv5_rec_mobile/ppocrv5_eslav_dict.txt", "3e95f1581557162870cacdba5af91a4c6be2890710d395b0c3c7578e7ee5e6eb");

    private static readonly ModelFile[] All = [Detector, Classifier, Recognizer, Keys, CyrillicRecognizer, CyrillicKeys];

    /// <summary>내려받는 크기(대략). 설정 화면 안내용</summary>
    public const string ApproximateSize = "약 40 MB";

    /// <summary>모델을 두는 폴더(config.json 처럼 프로그램 폴더 안)</summary>
    public static string Folder => System.IO.Path.Combine(AppContext.BaseDirectory, "ocr-models");

    public static string PathOf(ModelFile file) => System.IO.Path.Combine(Folder, file.Name);

    /// <summary>모델 파일이 모두 있는지. 내려받을 때 SHA-256 을 확인한 뒤에만 제 이름으로 두므로 있는지만 본다</summary>
    public static bool IsInstalled => All.All(file => File.Exists(PathOf(file)));

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        // 큰 파일을 받으므로 전체 시간 제한은 두지 않고, 응답이 멈추면 취소 토큰으로 끊는다
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Name}/{AppInfo.VersionText}");
        return http;
    }

    /// <summary>없는 모델 파일을 내려받는다. progress 에는 "12 / 40 MB" 같은 진행 글을 보낸다</summary>
    public static async Task DownloadAsync(IProgress<string>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(Folder);
        var missing = All.Where(file => !File.Exists(PathOf(file))).ToList();
        for (int i = 0; i < missing.Count; i++)
        {
            ModelFile file = missing[i];
            string target = PathOf(file);
            string part = target + ".part";
            string prefix = $"모델 내려받는 중 ({i + 1}/{missing.Count})";
            progress?.Report(prefix + "…");
            try
            {
                // 응답 머리말도 30초 안에 오지 않으면 끊는다
                HttpResponseMessage head;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    wait.CancelAfter(TimeSpan.FromSeconds(30));
                    try { head = await Http.GetAsync(BaseUrl + file.Path, HttpCompletionOption.ResponseHeadersRead, wait.Token); }
                    catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                    {
                        throw new IOException("30초 동안 응답이 없습니다");
                    }
                }
                using (var response = head)
                {
                    response.EnsureSuccessStatusCode();
                    long? total = response.Content.Headers.ContentLength;
                    await using Stream input = await response.Content.ReadAsStreamAsync(cancel);
                    await using FileStream output = File.Create(part);
                    var buffer = new byte[81920];
                    long done = 0;
                    long lastReport = 0;
                    while (true)
                    {
                        // 30초 동안 한 바이트도 오지 않으면 끊는다
                        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                        stall.CancelAfter(TimeSpan.FromSeconds(30));
                        int read;
                        try { read = await input.ReadAsync(buffer, stall.Token); }
                        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                        {
                            throw new IOException("30초 동안 응답이 없습니다");
                        }
                        if (read == 0) break;
                        await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                        done += read;
                        if (done - lastReport >= 1 << 20)
                        {
                            lastReport = done;
                            progress?.Report(total is > 0
                                ? $"{prefix} {done >> 20} / {total.Value >> 20} MB"
                                : $"{prefix} {done >> 20} MB");
                        }
                    }
                }

                string hash;
                await using (FileStream written = File.OpenRead(part))
                    hash = Convert.ToHexString(await SHA256.HashDataAsync(written, cancel));
                if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{file.Name} 파일이 예상과 다릅니다(내려받기 중 손상됐을 수 있음)");
                File.Move(part, target, true);
            }
            finally
            {
                try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { /* 다음에 받을 때 덮어쓴다 */ }
            }
        }
        progress?.Report("모델 설치됨");
    }
}

/// <summary>
/// PaddleOCR(PP-OCRv6) 로 글자를 읽는다. 인터넷 없이 PC 안에서 동작한다.
/// 중국어·일본어·알파벳은 기본 모델, 러시아어 등 키릴 문자는 키릴 모델로 읽는다. 한글은 읽지 못한다.
/// </summary>
internal static class PaddleOcr
{
    private static readonly SemaphoreSlim Gate = new(1, 1);   // 모델 하나는 한 번에 하나만 돌린다
    private static RapidOcr? _main;
    private static RapidOcr? _cyrillic;

    // 기본 옵션은 짧은 변을 736 픽셀까지 늘려 작은 캡처도 몇 초씩 걸리므로 늘리지 않게 한다(실측 6초 → 0.4초)
    private static readonly RapidOcrOptions Options = RapidOcrOptions.PPOCRv6 with { LimitSideLen = 0 };

    /// <summary>그림을 읽어 줄마다 글과 자리(원래 그림 기준 픽셀)를 돌려준다</summary>
    public static Task<List<OcrLine>> ReadAsync(Bitmap source, bool cyrillic) => Task.Run(async () =>
    {
        // 아주 작은 글은 키워서 넘긴다
        double factor = source.Height < 40 ? 2 : 1;
        using SKBitmap image = ToSkia(source, factor);
        await Gate.WaitAsync();
        // 창이 안 보이는 트레이 프로그램은 Windows 가 절전 코어로 돌려 3~4배 느려진다(실측 0.17초 → 0.6초).
        // 읽는 동안만 절전 제한을 풀고, 끝나면 Windows 가 정하게 되돌린다
        SetPowerThrottling(false);
        try
        {
            RapidOcr engine = cyrillic
                ? _cyrillic ??= Load(OcrModels.CyrillicRecognizer, OcrModels.CyrillicKeys)
                : _main ??= Load(OcrModels.Recognizer, OcrModels.Keys);
            OcrResult result = engine.Detect(image, Options);
            var lines = new List<OcrLine>();
            foreach (var block in result.TextBlocks)
            {
                string text = block.Text.Trim();
                // 읽지 못하는 문자(한글 등)의 줄은 ":" 같은 부호만 남으므로 버린다
                if (!text.Any(char.IsLetterOrDigit) || block.BoxPoints.Length == 0) continue;
                float left = block.BoxPoints.Min(p => p.X), right = block.BoxPoints.Max(p => p.X);
                float top = block.BoxPoints.Min(p => p.Y), bottom = block.BoxPoints.Max(p => p.Y);
                lines.Add(new OcrLine(RectangleF.FromLTRB(
                    (float)(left / factor), (float)(top / factor), (float)(right / factor), (float)(bottom / factor)), text));
            }
            return lines;
        }
        finally
        {
            SetPowerThrottling(true);
            Gate.Release();
        }
    });

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, int size);

    /// <summary>allow=false 면 이 프로그램을 절전 코어로 늦추지 않게 하고, true 면 Windows 기본 동작으로 되돌린다</summary>
    private static void SetPowerThrottling(bool allow)
    {
        const int processPowerThrottling = 4;
        const uint executionSpeed = 1;
        var state = new PowerThrottlingState { Version = 1, ControlMask = allow ? 0 : executionSpeed, StateMask = 0 };
        // 실패해도(오래된 Windows 등) 느릴 뿐이므로 결과는 보지 않는다
        SetProcessInformation(GetCurrentProcess(), processPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
    }

    private static RapidOcr Load(OcrModels.ModelFile recognizer, OcrModels.ModelFile keys)
    {
        var engine = new RapidOcr();
        // 스레드를 CPU 수만큼 쓰면 오히려 느리다(실측 28코어: 전부 1.7초, 4개 0.4초)
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        engine.InitModels(OcrModels.PathOf(OcrModels.Detector), OcrModels.PathOf(OcrModels.Classifier),
            OcrModels.PathOf(recognizer), OcrModels.PathOf(keys), threads);
        return engine;
    }

    private static SKBitmap ToSkia(Bitmap source, double factor)
    {
        int width = Math.Max(1, (int)(source.Width * factor));
        int height = Math.Max(1, (int)(source.Height * factor));
        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, width, height), new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
        }
        using var stream = new MemoryStream();
        scaled.Save(stream, ImageFormat.Png);
        stream.Position = 0;
        return SKBitmap.Decode(stream) ?? throw new InvalidOperationException("그림을 읽지 못했습니다.");
    }
}
