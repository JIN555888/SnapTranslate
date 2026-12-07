# SnapTranslate 아이콘(app.ico)을 그려서 만든다.
# 사용: powershell -File tools\make-icon.ps1 -Out app.ico [-Preview preview.png]
param(
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Preview
)

Add-Type -AssemblyName System.Drawing

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $d = $r * 2
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

# 글자 하나를 윤곽선으로 만들어, 가운데가 (cx, cy) 에 오고 높이가 h 가 되게 놓는다
function New-GlyphPath([string]$text, [single]$cx, [single]$cy, [single]$h) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $family = New-Object Drawing.FontFamily 'Malgun Gothic'
    $format = [Drawing.StringFormat]::GenericTypographic
    $path.AddString($text, $family, [int][Drawing.FontStyle]::Bold, [single]100, (New-Object Drawing.PointF 0, 0), $format)
    $b = $path.GetBounds()
    [single]$k = $h / $b.Height
    $m = New-Object Drawing.Drawing2D.Matrix
    $m.Translate($cx, $cy)
    $m.Scale($k, $k)
    $m.Translate(-($b.X + $b.Width / 2), -($b.Y + $b.Height / 2))
    $path.Transform($m)
    return $path
}

# 한 변이 $s 픽셀인 아이콘 그림 한 장.
# 모양: 남색 둥근 사각형 + 노란 캡처 꺾쇠(왼쪽 위·오른쪽 아래) + 작은 "A" 에서 큰 "가" 로(번역)
function New-IconBitmap([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([Drawing.Color]::Transparent)

    # 바탕: 둥근 사각형에 파랑 → 남색 대각선 그라데이션
    [single]$m = [Math]::Max(0.5, $s * 0.03)
    [single]$side = $s - 2 * $m
    [single]$radius = $side * 0.24
    $body = New-RoundedPath $m $m $side $side $radius
    $rect = New-Object Drawing.RectangleF $m, $m, $side, $side
    $top = [Drawing.Color]::FromArgb(255, 92, 140, 255)
    $bottom = [Drawing.Color]::FromArgb(255, 38, 52, 190)
    $fill = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, $top, $bottom, ([single]45)
    $g.FillPath($fill, $body)

    # 노란 캡처 꺾쇠: 왼쪽 위와 오른쪽 아래(영역을 고르는 모양)
    $yellow = [Drawing.Color]::FromArgb(255, 255, 204, 64)
    [single]$inset = $m + $side * 0.14
    [single]$len = $side * 0.2
    [single]$far = $s - $inset
    $pen = New-Object Drawing.Pen $yellow, ([single][Math]::Max(1.6, $s * 0.065))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    foreach ($c in @(
            @($inset, ($inset + $len), $inset, $inset, ($inset + $len), $inset),
            @($far, ($far - $len), $far, $far, ($far - $len), $far))) {
        $pts = [Drawing.PointF[]]@(
            (New-Object Drawing.PointF ([single]$c[0]), ([single]$c[1])),
            (New-Object Drawing.PointF ([single]$c[2]), ([single]$c[3])),
            (New-Object Drawing.PointF ([single]$c[4]), ([single]$c[5])))
        $g.DrawLines($pen, $pts)
    }

    if ($s -ge 32) {
        # 작은 "A"(원문) 에서 큰 "가"(번역) 로
        $a = New-GlyphPath 'A' ($s * 0.35) ($s * 0.36) ($side * 0.26)
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(185, 255, 255, 255))), $a)
        $ga = New-GlyphPath ([string][char]0xAC00) ($s * 0.6) ($s * 0.6) ($side * 0.4)
        $shadowPath = $ga.Clone()
        $down = New-Object Drawing.Drawing2D.Matrix
        $down.Translate(0, [single]($s * 0.02))
        $shadowPath.Transform($down)
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(80, 10, 20, 90))), $shadowPath)
        $g.FillPath([Drawing.Brushes]::White, $ga)
    }
    else {
        # 작은 아이콘은 "가" 하나만 크게
        $ga = New-GlyphPath ([string][char]0xAC00) ($s * 0.5) ($s * 0.52) ($side * 0.56)
        $g.FillPath([Drawing.Brushes]::White, $ga)
    }

    $g.Dispose()
    return $bmp
}

# 32비트 그림을 ICO 안에 넣는 DIB 형식(BITMAPINFOHEADER + 아래에서 위 순서 픽셀 + 빈 AND 마스크)으로 바꾼다
function ConvertTo-IconDib([Drawing.Bitmap]$bmp) {
    $s = $bmp.Width
    $data = $bmp.LockBits((New-Object Drawing.Rectangle 0, 0, $s, $s), 'ReadOnly', 'Format32bppArgb')
    $pixels = New-Object byte[] ($s * $s * 4)
    for ($y = 0; $y -lt $s; $y++) {
        # 화면 위쪽 줄이 파일에서는 맨 뒤에 온다
        $row = [IntPtr]::Add($data.Scan0, $y * $data.Stride)
        [Runtime.InteropServices.Marshal]::Copy($row, $pixels, ($s - 1 - $y) * $s * 4, $s * 4)
    }
    $bmp.UnlockBits($data)

    $maskStride = [int]([Math]::Ceiling($s / 32.0) * 4)
    $ms = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $ms
    $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2))
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]0)
    $w.Write([int]($pixels.Length + $maskStride * $s))
    $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    $w.Write($pixels)
    $w.Write((New-Object byte[] ($maskStride * $s)))
    $w.Flush()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    if ($s -ge 256) {
        # 256 크기는 PNG 로 넣는다(Windows 표준)
        $ms = New-Object IO.MemoryStream
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
        $bytes = $ms.ToArray()
        if ($Preview) { $bmp.Save($Preview, [Drawing.Imaging.ImageFormat]::Png) }
    }
    else {
        $bytes = ConvertTo-IconDib $bmp
    }
    $images += , @($s, $bytes)
    $bmp.Dispose()
}

# ICO 파일: 머리말(6바이트) + 항목 목록(크기마다 16바이트) + 그림 데이터
$file = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $file
$writer.Write([int16]0); $writer.Write([int16]1); $writer.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $s = $image[0]; $bytes = [byte[]]$image[1]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $writer.Write([byte]$dim); $writer.Write([byte]$dim); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([int16]1); $writer.Write([int16]32)
    $writer.Write([int]$bytes.Length); $writer.Write([int]$offset)
    $offset += $bytes.Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image[1]) }
$writer.Flush()
[IO.File]::WriteAllBytes($Out, $file.ToArray())
"wrote $Out ($($file.Length) bytes, sizes: $($sizes -join ', '))"
