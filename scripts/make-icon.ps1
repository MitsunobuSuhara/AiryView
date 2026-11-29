$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Drawing
$taskSource = [Drawing.Bitmap]::new((Join-Path $taskRoot 'assets\icons\AiryView-crane-curved.png'))
$taskSizes = @(16,24,32,48,64,128,256)
function New-TaskbarArtwork([Drawing.Bitmap]$source) {
    # 採用画像の鶴を囲む範囲を使う。各行を円の内幅に合わせ、くちばし・翼・尾を残す。
    $size = $source.Width
    $art = [Drawing.Bitmap]::new($size,$size)
    $g = [Drawing.Graphics]::FromImage($art)
    $teal = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(16,58,69))
    try {
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.FillEllipse($teal,0,0,$size-1,$size-1)
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBilinear
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
        # 528pxの採用画像で測った、翼の先から胴の下までを含む領域。
        $crop = [Drawing.RectangleF]::new(32,85,431,327)
        for ($y=0; $y -lt $size; $y++) {
            $relativeY = 2 * ($y + 0.5) / $size - 1
            $width = [Math]::Round(($size-3) * [Math]::Sqrt(1 - $relativeY * $relativeY))
            $row = [Drawing.Rectangle]::new([int](($size-$width)/2),$y,[int]$width,1)
            $srcY = [single]($crop.Top + $y * $crop.Height / $size)
            $g.DrawImage($source,$row,$crop.Left,$srcY,$crop.Width,[single]($crop.Height/$size),[Drawing.GraphicsUnit]::Pixel)
        }
        return $art
    } catch { $art.Dispose(); throw }
    finally { $teal.Dispose(); $g.Dispose() }
}
function Write-Icon([Drawing.Bitmap]$artwork, [string]$name) {
    $taskPngs = [Collections.Generic.List[byte[]]]::new()
    foreach ($taskSize in $taskSizes) {
        $taskBitmap = [Drawing.Bitmap]::new($taskSize,$taskSize)
        $taskGraphics = [Drawing.Graphics]::FromImage($taskBitmap)
        $taskMemory = [IO.MemoryStream]::new()
        try {
            $taskGraphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $taskGraphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $taskGraphics.Clear([Drawing.Color]::Transparent)
            $taskGraphics.DrawImage($artwork,0,0,$taskSize,$taskSize)
            $taskBitmap.Save($taskMemory,[Drawing.Imaging.ImageFormat]::Png)
            $taskPngs.Add($taskMemory.ToArray())
        } finally { $taskMemory.Dispose(); $taskGraphics.Dispose(); $taskBitmap.Dispose() }
    }
    $taskFile = [IO.File]::Create((Join-Path $taskRoot "assets\icons\$name"))
    $taskWriter = [IO.BinaryWriter]::new($taskFile)
    try {
        $taskWriter.Write([uint16]0); $taskWriter.Write([uint16]1); $taskWriter.Write([uint16]$taskSizes.Count)
        $taskOffset = 6 + 16*$taskSizes.Count
        for ($taskIndex=0; $taskIndex -lt $taskSizes.Count; $taskIndex++) {
            $taskByteSize = if ($taskSizes[$taskIndex] -eq 256) {0} else {$taskSizes[$taskIndex]}
            $taskWriter.Write([byte]$taskByteSize); $taskWriter.Write([byte]$taskByteSize)
            $taskWriter.Write([byte]0); $taskWriter.Write([byte]0); $taskWriter.Write([uint16]1); $taskWriter.Write([uint16]32)
            $taskWriter.Write([uint32]$taskPngs[$taskIndex].Length); $taskWriter.Write([uint32]$taskOffset)
            $taskOffset += $taskPngs[$taskIndex].Length
        }
        foreach ($taskPng in $taskPngs) { $taskWriter.Write($taskPng) }
    } finally { $taskWriter.Dispose(); $taskFile.Dispose() }
}

try {
    Write-Icon $taskSource 'AiryView.ico'
    $taskbarSource = New-TaskbarArtwork $taskSource
    try { Write-Icon $taskbarSource 'AiryView-taskbar.ico' }
    finally { $taskbarSource.Dispose() }
} finally { $taskSource.Dispose() }
