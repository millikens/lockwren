param([string]$Out)
# Lockwren icon: smooth keyhole wren, upright, on the unlock screen's blue gradient.
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force "$Out\png" | Out-Null
$blue1 = [System.Drawing.Color]::FromArgb(255,0x0F,0x6C,0xBD)
$blue2 = [System.Drawing.Color]::FromArgb(255,0x0A,0x3D,0x6E)
$white = [System.Drawing.Color]::White
function P($x,$y){ New-Object System.Drawing.PointF $x,$y }

function Draw-Icon([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size,$size,([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $g.ScaleTransform($size/100.0, $size/100.0)
  $small = $size -le 24
  $gb = New-Object System.Drawing.Drawing2D.LinearGradientBrush (P 0 0),(P 100 100),$blue1,$blue2
  $wb = New-Object System.Drawing.SolidBrush $white
  # rounded tile
  $r = 22; $t = New-Object System.Drawing.Drawing2D.GraphicsPath
  $t.AddArc(0,0,2*$r,2*$r,180,90); $t.AddArc(100-2*$r,0,2*$r,2*$r,270,90)
  $t.AddArc(100-2*$r,100-2*$r,2*$r,2*$r,0,90); $t.AddArc(0,100-2*$r,2*$r,2*$r,90,90); $t.CloseFigure()
  $g.FillPath($gb,$t)
  # smooth wren outline (cubic beziers from the beak tip)
  $segs = @(@(84,36,80,28,70,28),@(60,28,55,36,53,42),@(48,46,40,46,34,42),@(30,34,26,22,22,14),
            @(20,12,16,13,16,17),@(17,30,20,44,24,54),@(28,72,44,80,58,76),@(72,72,80,60,80,50),@(82,46,86,44,90,40))
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath; $c = @(90,40)
  foreach ($s in $segs) { $p.AddBezier((P $c[0] $c[1]),(P $s[0] $s[1]),(P $s[2] $s[3]),(P $s[4] $s[5])); $c = @($s[4],$s[5]) }
  $p.CloseFigure(); $g.FillPath($wb,$p)
  # cut-outs painted with the same gradient so the tile shows through
  # keyhole sits 2 units up (1 at small sizes, where the white above it is already thin)
  if ($small) {
    $g.FillEllipse($gb,42,47.5,17,17)
    $g.FillPolygon($gb,[System.Drawing.PointF[]]@((P 46.5 60),(P 54.5 60),(P 58 75),(P 43 75)))
  } else {
    $g.FillEllipse($gb,72,35,5,5)
    $g.FillEllipse($gb,44,49,13,13)
    $g.FillPolygon($gb,[System.Drawing.PointF[]]@((P 47.5 59),(P 53.5 59),(P 56 72),(P 45 72)))
  }
  $g.Dispose()
  $f = "$Out\png\lockwren-$size.png"
  $bmp.Save($f,[System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  return $f
}

$files = @{}
foreach ($z in 16,20,24,32,40,48,64,128,256,512,1024) { $files[$z] = Draw-Icon $z }

# Windows .ico (PNG entries)
$ico = 16,20,24,32,40,48,64,256
$ms = New-Object System.IO.MemoryStream; $w = New-Object System.IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$ico.Count)
$data = $ico | ForEach-Object { ,[System.IO.File]::ReadAllBytes($files[$_]) }
$off = 6 + 16*$ico.Count
for ($i=0; $i -lt $ico.Count; $i++) {
  $z = $ico[$i]; $b = if ($z -ge 256) {0} else {$z}
  $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$data[$i].Length); $w.Write([uint32]$off)
  $off += $data[$i].Length
}
foreach ($d in $data) { $w.Write($d) }
[System.IO.File]::WriteAllBytes("$Out\lockwren.ico", $ms.ToArray())

# macOS .icns (PNG entries, big-endian lengths)
function BE([uint32]$v) { $b=[BitConverter]::GetBytes($v); [Array]::Reverse($b); $b }
$map = @(@('ic11',32),@('ic12',64),@('ic07',128),@('ic13',256),@('ic08',256),@('ic14',512),@('ic09',512),@('ic10',1024))
$body = New-Object System.Collections.Generic.List[byte]
foreach ($m in $map) {
  $d = [System.IO.File]::ReadAllBytes($files[$m[1]])
  $body.AddRange([Text.Encoding]::ASCII.GetBytes($m[0])); $body.AddRange([byte[]](BE (8+$d.Length))); $body.AddRange($d)
}
$all = New-Object System.Collections.Generic.List[byte]
$all.AddRange([Text.Encoding]::ASCII.GetBytes('icns')); $all.AddRange([byte[]](BE (8+$body.Count))); $all.AddRange($body)
[System.IO.File]::WriteAllBytes("$Out\lockwren.icns", $all.ToArray())
