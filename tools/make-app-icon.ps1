# Generates app.ico for the Park View Drugs Inventory Dashboard.
# Brand-derived tile: navy->teal gradient rounded square, white "PV" monogram,
# and three light-teal bars suggesting inventory analytics. Run from the repo root:
#   powershell -ExecutionPolicy Bypass -File tools\make-app-icon.ps1
Add-Type -AssemblyName System.Drawing

function New-IconImage {
  param([int]$Size)
  $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
  $g.Clear([System.Drawing.Color]::Transparent)

  $rect = New-Object System.Drawing.Rectangle(0, 0, $Size, $Size)
  $topColor = [System.Drawing.Color]::FromArgb(255, 21, 63, 95)   # #153f5f
  $bottomColor = [System.Drawing.Color]::FromArgb(255, 11, 95, 99) # #0b5f63
  $gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    $rect, $topColor, $bottomColor,
    [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)

  $radius = [float]($Size * 0.20)
  $d = [float]($radius * 2)
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddArc(0, 0, $d, $d, 180, 90)
  $path.AddArc([float]($Size - $d), 0, $d, $d, 270, 90)
  $path.AddArc([float]($Size - $d), [float]($Size - $d), $d, $d, 0, 90)
  $path.AddArc(0, [float]($Size - $d), $d, $d, 90, 90)
  $path.CloseFigure()
  $g.FillPath($gradient, $path)

  # subtle top highlight
  $hiBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(38, 255, 255, 255))
  $hiRect = [System.Drawing.RectangleF]::new([float](0), [float]($Size * 0.05), [float]$Size, [float]($Size * 0.11))
  $g.FillEllipse($hiBrush, $hiRect)
  $hiBrush.Dispose()

  # monogram
  $font = New-Object System.Drawing.Font('Segoe UI', [float]($Size * 0.40), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object System.Drawing.StringFormat
  $sf.Alignment = [System.Drawing.StringAlignment]::Center
  $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
  $textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
  $textRect = [System.Drawing.RectangleF]::new([float](0), [float]($Size * 0.02), [float]$Size, [float]($Size * 0.60))
  $g.DrawString('PV', $font, $textBrush, $textRect, $sf)
  $textBrush.Dispose()
  $font.Dispose()
  $sf.Dispose()

  # analytics bars
  $barBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 126, 225, 212)) # #7ee1d4
  $barW = [float]($Size * 0.10)
  $gap = [float]($Size * 0.05)
  $baseY = [float]($Size * 0.88)
  $totalW = [float](3 * $barW + 2 * $gap)
  $startX = [float](($Size - $totalW) / 2)
  $heights = @([float]($Size * 0.16), [float]($Size * 0.30), [float]($Size * 0.22))
  for ($i = 0; $i -lt 3; $i++) {
    $barX = [float]($startX + $i * ($barW + $gap))
    $barY = [float]($baseY - $heights[$i])
    $barRect = [System.Drawing.RectangleF]::new($barX, $barY, $barW, $heights[$i])
    $g.FillRectangle($barBrush, $barRect)
  }
  $barBrush.Dispose()
  $gradient.Dispose()
  $path.Dispose()
  $g.Dispose()
  return $bmp
}

# Converts a 32bpp bitmap into a bottom-up DIB (BITMAPINFOHEADER + BGRA + AND mask).
function ConvertTo-Dib {
  param($Bmp)
  $w = $Bmp.Width
  $h = $Bmp.Height
  $rowBytes = [int][math]::Ceiling($w / 8.0)
  $rowBytes = ($rowBytes + 3) -band -4
  $ms = New-Object System.IO.MemoryStream
  $writer = [System.IO.BinaryWriter]::new($ms)
  $writer.Write([uint32]40)
  $writer.Write([int32]$w)
  $writer.Write([int32]($h * 2))
  $writer.Write([uint16]1)
  $writer.Write([uint16]32)
  $writer.Write([uint32]0)
  $writer.Write([uint32]($w * $h * 4 + $rowBytes * $h))
  $writer.Write([int32]0)
  $writer.Write([int32]0)
  $writer.Write([uint32]0)
  $writer.Write([uint32]0)
  for ($y = $h - 1; $y -ge 0; $y--) {
    for ($x = 0; $x -lt $w; $x++) {
      $c = $Bmp.GetPixel($x, $y)
      $writer.Write([byte]$c.B); $writer.Write([byte]$c.G); $writer.Write([byte]$c.R); $writer.Write([byte]$c.A)
    }
  }
  $zeroRow = New-Object byte[] $rowBytes
  for ($y = 0; $y -lt $h; $y++) { $writer.Write($zeroRow) }
  $writer.Flush()
  $result = $ms.ToArray()
  $writer.Dispose()
  $ms.Dispose()
  return ,$result
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = foreach ($s in $sizes) { New-IconImage -Size $s }
$dibs = foreach ($img in $images) { ConvertTo-Dib -Bmp $img }

$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($out)
$bw.Write([uint16]0)           # reserved
$bw.Write([uint16]1)           # type: icon
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $w = $sizes[$i]
  $wByte = if ($w -ge 256) { 0 } else { $w }
  $bw.Write([byte]$wByte)
  $bw.Write([byte]$wByte)
  $bw.Write([byte]0)
  $bw.Write([byte]0)
  $bw.Write([uint16]1)
  $bw.Write([uint16]32)
  $bw.Write([uint32]$dibs[$i].Length)
  $bw.Write([uint32]$offset)
  $offset += $dibs[$i].Length
}
for ($i = 0; $i -lt $dibs.Count; $i++) { $bw.Write($dibs[$i]) }
$bw.Flush()

$iconPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'app.ico'
[System.IO.File]::WriteAllBytes($iconPath, $out.ToArray())
Write-Output "Wrote $iconPath ($((Get-Item $iconPath).Length) bytes, $($sizes.Count) sizes)"

foreach ($img in $images) { $img.Dispose() }
