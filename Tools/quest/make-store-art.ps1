# Makes the Meta Horizon Store branded images of VRoom from docs/icon.png into docs/store/.
# Sizes follow https://developers.meta.com/vr/resources/asset-guidelines/ (24-bit PNG, exact title on covers).
# Run: powershell -ExecutionPolicy Bypass -File tools/quest/make-store-art.ps1
param([string]$Title = "VRoom")

Add-Type -AssemblyName System.Drawing
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$Out = Join-Path $Root "docs\store"
New-Item -ItemType Directory -Force $Out | Out-Null
$LogoSolid = [System.Drawing.Image]::FromFile((Join-Path $Root "docs\icon.png"))

# The logo art is light on pure black: turn the black into transparency (alpha = brightest channel),
# so the logo glows over the cover background instead of sitting in a black square.
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class GlowAlpha {
    public static Bitmap FromBlack(Image src) {
        var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
        var r = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var d = bmp.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * d.Height];
        Marshal.Copy(d.Scan0, px, 0, px.Length);
        for (int i = 0; i < px.Length; i += 4) {
            int b = px[i], gg = px[i + 1], rr = px[i + 2];
            int a = Math.Max(rr, Math.Max(gg, b));
            if (a == 0) { px[i + 3] = 0; continue; }
            px[i] = (byte)(b * 255 / a); px[i + 1] = (byte)(gg * 255 / a); px[i + 2] = (byte)(rr * 255 / a); px[i + 3] = (byte)a;
        }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        bmp.UnlockBits(d);
        return bmp;
    }
}
"@
$Logo = [GlowAlpha]::FromBlack($LogoSolid)

function New-Canvas([int]$W, [int]$H) {
    $bmp = New-Object System.Drawing.Bitmap $W, $H, ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"; $g.InterpolationMode = "HighQualityBicubic"
    $g.PixelOffsetMode = "HighQuality"; $g.TextRenderingHint = "AntiAlias"
    $g.Clear([System.Drawing.Color]::Black)
    # soft violet glow behind the content, fading to the logo's black
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddEllipse([int](-$W * 0.25), [int](-$H * 0.35), [int]($W * 1.5), [int]($H * 1.7))
    $glow = New-Object System.Drawing.Drawing2D.PathGradientBrush $path
    $glow.CenterColor = [System.Drawing.Color]::FromArgb(255, 46, 18, 92)
    $glow.SurroundColors = @([System.Drawing.Color]::Black)
    $glow.FocusScales = New-Object System.Drawing.PointF 0.05, 0.05
    $g.FillRectangle($glow, 0, 0, $W, $H)
    return @{ Bmp = $bmp; G = $g }
}

function Get-TitleFont([float]$Px) { New-Object System.Drawing.Font "Segoe UI Semibold", $Px, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel) }

function Draw-Title($g, [string]$Text, [float]$Px, [float]$X, [float]$Y) {
    $font = Get-TitleFont $Px
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath ([System.Drawing.Drawing2D.FillMode]::Winding)
    $path.AddString($Text, $font.FontFamily, [int]$font.Style, $Px, (New-Object System.Drawing.PointF $X, $Y), [System.Drawing.StringFormat]::GenericTypographic)
    $b = $path.GetBounds()
    $rect = New-Object System.Drawing.RectangleF $b.X, ($b.Y - 2), $b.Width, ($b.Height + 4)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::White), ([System.Drawing.Color]::FromArgb(255, 205, 180, 255)), ([System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
    $g.FillPath($brush, $path)
}

function Measure-Title($g, [string]$Text, [float]$Px) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $font = Get-TitleFont $Px
    $path.AddString($Text, $font.FontFamily, [int]$font.Style, $Px, (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    return $path.GetBounds()
}

# Logo beside the title, the pair centred: hero, landscape, mini
function Save-Horizontal([string]$Name, [int]$W, [int]$H, [int]$LogoPx, [float]$TextPx) {
    $c = New-Canvas $W $H; $g = $c.G
    $b = Measure-Title $g $Title $TextPx
    $gap = [int]($LogoPx * 0.02)
    $total = $LogoPx + $gap + $b.Width
    $x = ($W - $total) / 2
    $g.DrawImage($Logo, [int]$x, [int](($H - $LogoPx) / 2), $LogoPx, $LogoPx)
    Draw-Title $g $Title $TextPx ($x + $LogoPx + $gap - $b.X) (($H - $b.Height) / 2 - $b.Y)
    $c.Bmp.Save((Join-Path $Out $Name), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $c.Bmp.Dispose()
}

# Logo above the title: square, portrait
function Save-Vertical([string]$Name, [int]$W, [int]$H, [int]$LogoPx, [float]$TextPx) {
    $c = New-Canvas $W $H; $g = $c.G
    $b = Measure-Title $g $Title $TextPx
    $gap = [int]($LogoPx * -0.07)   # the logo art has dark padding at its bottom
    $total = $LogoPx + $gap + $b.Height
    $y = ($H - $total) / 2
    $g.DrawImage($Logo, [int](($W - $LogoPx) / 2), [int]$y, $LogoPx, $LogoPx)
    Draw-Title $g $Title $TextPx (($W - $b.Width) / 2 - $b.X) ($y + $LogoPx + $gap - $b.Y)
    $c.Bmp.Save((Join-Path $Out $Name), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $c.Bmp.Dispose()
}

Save-Horizontal "hero-cover-3000x900.png"      3000 900  700 300
Save-Horizontal "cover-landscape-2560x1440.png" 2560 1440 900 380
Save-Horizontal "mini-landscape-1080x360.png"   1080 360  300 128
Save-Vertical   "cover-square-1440x1440.png"    1440 1440 900 230
Save-Vertical   "cover-portrait-1008x1440.png"  1008 1440 820 200

# Icon: the logo alone, solid, square corners (the art's black corners fill it)
$c = New-Canvas 512 512
$c.G.Clear([System.Drawing.Color]::Black)
$c.G.DrawImage($LogoSolid, 0, 0, 512, 512)
$c.Bmp.Save((Join-Path $Out "icon-512x512.png"), [System.Drawing.Imaging.ImageFormat]::Png); $c.G.Dispose(); $c.Bmp.Dispose()

$Logo.Dispose(); $LogoSolid.Dispose()
Get-ChildItem $Out -Filter *.png | ForEach-Object { "{0}  {1:N0} KB" -f $_.Name, ($_.Length / 1KB) }
