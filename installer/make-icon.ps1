# 프로그램 아이콘(src/app.ico)을 그린다. 급락하는 프레임 그래프 모양.
param([Parameter(Mandatory)][string]$Output)
Add-Type -AssemblyName System.Drawing
$images = foreach ($size in 16, 32, 48, 256) {
    $bitmap = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bitmap); $g.SmoothingMode = 'AntiAlias'
    $k = $size / 64.0; $r = 24 * $k; $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $r, $r, 180, 90); $path.AddArc($size - $r, 0, $r, $r, 270, 90); $path.AddArc($size - $r, $size - $r, $r, $r, 0, 90); $path.AddArc(0, $size - $r, $r, $r, 90, 90); $path.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(27, 100, 190))), $path)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), ([single](6 * $k)); $pen.LineJoin = 'Round'; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $points = @(@(10, 22), @(24, 22), @(33, 46), @(42, 22), @(54, 22)) | ForEach-Object { New-Object Drawing.PointF ([single]($_[0] * $k)), ([single]($_[1] * $k)) }
    $g.DrawLines($pen, [Drawing.PointF[]]$points); $g.Dispose()
    $stream = New-Object IO.MemoryStream; $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png); , @($size, $stream.ToArray())
}
$writer = New-Object IO.BinaryWriter ([IO.File]::Create($Output))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count); $offset = 6 + 16 * $images.Count
foreach ($i in $images) { $b = [byte]($i[0] % 256); $writer.Write($b); $writer.Write($b); $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$i[1].Length); $writer.Write([uint32]$offset); $offset += $i[1].Length }
foreach ($i in $images) { $writer.Write([byte[]]$i[1]) }
$writer.Dispose()
