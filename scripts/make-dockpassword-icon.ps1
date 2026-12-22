# Genera l'icona di DockPassword: src/DockPassword/Assets/app.ico (più dimensioni) e una PNG grande di anteprima.
# Disegno: quadrato blu della suite con la mascotte bianca e la chiave gialla (src/DockStudio.UI/DockMascot.cs).
# Da rieseguire solo se cambia il logo.
param(
    [string]$Out = "$PSScriptRoot\..\src\DockPassword\Assets\app.ico",
    [string]$Preview = ""
)

Add-Type -AssemblyName System.Drawing

function Add-RoundRect($path, [single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 32.0

    $bg = New-Object System.Drawing.Drawing2D.GraphicsPath
    Add-RoundRect $bg (1 * $s) (1 * $s) (30 * $s) (30 * $s) (7 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x24, 0x47, 0xF5))), $bg)

    # La "D" a moduli bianca con gli occhi e la chiave gialla, dalle coordinate della mascotte.
    $white = [System.Drawing.Brushes]::White
    $g.TranslateTransform([single](1.6 * $s), [single](3.6 * $s))
    $g.ScaleTransform([single](0.22 * $s), [single](0.22 * $s))
    $bars = New-Object System.Drawing.Drawing2D.GraphicsPath
    Add-RoundRect $bars 22 18 16 78 4
    Add-RoundRect $bars 43 49 48 14 3
    $g.FillPath($white, $bars)
    # I due moduli curvi: una "D" piena, tagliata in alto e in basso.
    $d = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d.AddArc(13, 18, 78, 78, 270, 180)
    $d.AddLine(52, 96, 43, 96)
    $d.AddLine(43, 96, 43, 18)
    $d.CloseFigure()
    foreach ($clip in @(@(18, 26), @(68, 28))) {
        $g.SetClip((New-Object System.Drawing.RectangleF 43, $clip[0], 60, $clip[1]))
        $g.FillPath($white, $d)
        $g.ResetClip()
    }
    $ink = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x24, 0x47, 0xF5))
    foreach ($x in 55, 72) { $g.FillEllipse($ink, $x - 5, 28, 10, 10) }
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0xFF, 0xC9, 0x4D)), 8
    $pen.StartCap = 'Round'
    $pen.EndCap = 'Round'
    $g.DrawEllipse($pen, 98, 36, 17, 17)
    $g.DrawLine($pen, 106, 53, 106, 92)
    $g.DrawLine($pen, 106, 76, 116, 76)
    $g.DrawLine($pen, 106, 92, 116, 92)
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

# Formato ICO: intestazione + una voce per immagine + i dati PNG.
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = [System.Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) { $images.Add([byte[]](New-IconPng $size)) }

$ico = New-Object System.IO.MemoryStream
$w = [System.IO.BinaryWriter]::new($ico)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$images[$i].Length); $w.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
$target = [System.IO.Path]::GetFullPath($Out)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($target)) | Out-Null
[System.IO.File]::WriteAllBytes($target, $ico.ToArray())
Write-Host "Creato $target ($($ico.Length) byte, $($sizes.Count) dimensioni)"

if ($Preview) {
    # Anteprima: tutte le dimensioni affiancate su fondo chiaro e scuro.
    $sheet = New-Object System.Drawing.Bitmap 760, 300
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 246, 247, 249))
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 27, 28, 32))), 0, 150, 760, 150)
    foreach ($row in 0, 1) {
        $x = 12
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $img = [System.Drawing.Image]::FromStream((New-Object System.IO.MemoryStream (, $images[$i])))
            $dim = [math]::Min($sizes[$i], 128)
            $g.DrawImage($img, $x, 75 - $dim / 2 + 150 * $row, $dim, $dim)
            $x += $dim + 14
        }
    }
    $g.Dispose()
    $sheet.Save([System.IO.Path]::GetFullPath($Preview), [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "Anteprima $Preview"
}
