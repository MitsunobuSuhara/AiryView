$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Drawing
$taskSource = [Drawing.Bitmap]::new((Join-Path $taskRoot 'assets\icons\AiryView-crane-curved.png'))
$taskSizes = @(16,24,32,48,64,128,256)
function New-TaskbarArtwork([Drawing.Bitmap]$source) {
    # 1枚の原画を円の内側に配置し、胴から尾の先まで同じ倍率で描く。
    $size = $source.Width
    $art = [Drawing.Bitmap]::new($size,$size)
    $g = [Drawing.Graphics]::FromImage($art)
    $teal = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(16,58,69))
    $bird = [Drawing.TextureBrush]::new($source)
    try {
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $bird.TranslateTransform(-27,-31)
        $bird.ScaleTransform(1.10,1.25)
        $g.FillEllipse($teal,0,0,$size-1,$size-1)
        $g.FillEllipse($bird,0,0,$size-1,$size-1)
        return $art
    } catch { $art.Dispose(); throw }
    finally { $bird.Dispose(); $teal.Dispose(); $g.Dispose() }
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
