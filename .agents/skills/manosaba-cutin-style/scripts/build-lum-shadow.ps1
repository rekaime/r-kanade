param(
    [string]$PortraitPath = "",
    [string]$Directory = "",
    [string]$LumOutPath = "",
    [string]$ShadowOutPath = "",
    # Official-spec *_lum.png defaults (matched to RefuteCutIn ema_lum MeanA=227 & hiro_lum MeanA=238):
    # Total height = LumContentH + 2 * LumPadPx = 512px; runtime lumScale = 512 / LumContentH = 1.0847x
    [int]$LumContentH = 472,
    [int]$LumPadPx = 20,
    [int]$LumDilatePx = 5,
    [int]$LumBlurRad = 2,
    [int]$LumBlurPasses = 2,
    [double]$LumGain = 1.15,
    # Official-spec *_shadow.png defaults (matched to RefuteCutIn ema_shadow MeanA=228 & hiro_shadow MeanA=238):
    # Total height = ShadowContentH + 2 * ShadowPadPx = 512px; runtime shadowScale = 512 / ShadowContentH = 1.0159x
    [int]$ShadowContentH = 504,
    [int]$ShadowPadPx = 4,
    [int]$ShadowBlurRad = 1,
    [int]$ShadowBlurPasses = 1,
    [double]$ShadowGain = 1.12
)

if ([string]::IsNullOrWhiteSpace($PortraitPath) -and [string]::IsNullOrWhiteSpace($Directory)) {
    throw "Specify either -PortraitPath <file.png> or -Directory <portraits-dir>."
}

Add-Type -AssemblyName System.Drawing

$code = @"
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class ManosabaLumShadowBuilder
{
    private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

    /// <summary>
    /// Derives an official-spec Manosaba Cut-In pure-white RGBA mask (*_lum.png or *_shadow.png)
    /// directly from a matted foreground portrait PNG:
    ///   - *_lum.png:    uniform Euclidean disk dilation (+5px) + tight crisp feather (r=2, 2 passes) -> MeanA ~ 230-238
    ///   - *_shadow.png: zero dilation + 1px anti-aliased crisp silhouette (r=1, 1 pass) -> MeanA ~ 235-244
    /// Never uses heavy 30px fog blurs that dissolve the signature character-colored contour rim!
    /// </summary>
    public static Bitmap BuildOfficialWhiteAlpha(
        Bitmap tightSrc,
        int contentH,
        int padPx,
        int dilatePx,
        int blurRad,
        int passes,
        double gain,
        out string stats)
    {
        double sc = contentH / (double)tightSrc.Height;
        int sw = Math.Max(1, (int)Math.Round(tightSrc.Width * sc));
        int sh = contentH;

        Bitmap scaled = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(tightSrc, 0, 0, sw, sh);
        }

        int w = sw + padPx * 2;
        int h = sh + padPx * 2;
        double[] aBuf = new double[w * h];

        BitmapData sbd = scaled.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int ss = sbd.Stride;
        byte[] sbuf = new byte[Math.Abs(ss) * sh];
        Marshal.Copy(sbd.Scan0, sbuf, 0, sbuf.Length);
        scaled.UnlockBits(sbd);
        scaled.Dispose();

        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
                aBuf[(y + padPx) * w + (x + padPx)] = sbuf[y * ss + x * 4 + 3] / 255.0;

        // 1. Morphological Euclidean disk dilation for uniform tight contour rim expansion
        if (dilatePx > 0)
        {
            double[] dil = new double[w * h];
            int r2 = dilatePx * dilatePx;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    double mx = aBuf[y * w + x];
                    if (mx < 0.999)
                    {
                        int y0 = Math.Max(0, y - dilatePx), y1 = Math.Min(h - 1, y + dilatePx);
                        int x0 = Math.Max(0, x - dilatePx), x1 = Math.Min(w - 1, x + dilatePx);
                        for (int yy = y0; yy <= y1; yy++)
                        {
                            int dy2 = (yy - y) * (yy - y);
                            int ro = yy * w;
                            for (int xx = x0; xx <= x1; xx++)
                            {
                                int dx = xx - x;
                                if (dx * dx + dy2 <= r2)
                                {
                                    double v = aBuf[ro + xx];
                                    if (v > mx) mx = v;
                                }
                            }
                        }
                    }
                    dil[y * w + x] = mx;
                }
            }
            aBuf = dil;
        }

        // 2. Crisp short-radius separable box blur passes
        if (blurRad > 0 && passes > 0)
        {
            double[] tmp = new double[w * h];
            for (int p = 0; p < passes; p++)
            {
                double inv = 1.0 / (2 * blurRad + 1);
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    double s = 0;
                    for (int k = -blurRad; k <= blurRad; k++)
                        s += aBuf[row + Math.Max(0, Math.Min(w - 1, k))];
                    for (int x = 0; x < w; x++)
                    {
                        tmp[row + x] = s * inv;
                        s += aBuf[row + Math.Max(0, Math.Min(w - 1, x + blurRad + 1))]
                           - aBuf[row + Math.Max(0, Math.Min(w - 1, x - blurRad))];
                    }
                }
                for (int x = 0; x < w; x++)
                {
                    double s = 0;
                    for (int k = -blurRad; k <= blurRad; k++)
                        s += tmp[Math.Max(0, Math.Min(h - 1, k)) * w + x];
                    for (int y = 0; y < h; y++)
                    {
                        aBuf[y * w + x] = s * inv;
                        s += tmp[Math.Max(0, Math.Min(h - 1, y + blurRad + 1)) * w + x]
                           - tmp[Math.Max(0, Math.Min(h - 1, y - blurRad)) * w + x];
                    }
                }
            }
        }

        Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        BitmapData dbd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        int ds = dbd.Stride;
        byte[] dbuf = new byte[Math.Abs(ds) * h];

        int aGt0 = 0, aGt128 = 0, aGt240 = 0;
        double aSum = 0;
        for (int y = 0; y < h; y++)
        {
            int row = y * ds;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x * 4;
                byte a = (byte)Math.Round(Clamp01(aBuf[y * w + x] * gain) * 255.0);
                dbuf[idx] = 255; dbuf[idx + 1] = 255; dbuf[idx + 2] = 255; dbuf[idx + 3] = a;
                if (a > 0)
                {
                    aGt0++; aSum += a;
                    if (a >= 128) aGt128++;
                    if (a >= 240) aGt240++;
                }
            }
        }
        Marshal.Copy(dbuf, 0, dbd.Scan0, dbuf.Length);
        dst.UnlockBits(dbd);

        stats = string.Format("{0}x{1} | MeanA={2:F0} | A>=128={3:F1}% | A>=240={4:F1}%",
            w, h, aGt0 > 0 ? aSum / aGt0 : 0.0, 100.0 * aGt128 / (w * h), 100.0 * aGt240 / (w * h));
        return dst;
    }
}
"@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

$targets = @()
if (-not [string]::IsNullOrWhiteSpace($PortraitPath)) {
    $targets += (Resolve-Path $PortraitPath).Path
}
if (-not [string]::IsNullOrWhiteSpace($Directory)) {
    $dirPath = (Resolve-Path $Directory).Path
    $found = Get-ChildItem -Path $dirPath -Filter "*.png" -File | Where-Object {
        $_.BaseName -notmatch '(_lum|_shadow)$'
    } | Sort-Object Name
    foreach ($f in $found) { $targets += $f.FullName }
}

if ($targets.Count -eq 0) {
    throw "No foreground portrait PNG files found to process."
}

foreach ($srcPath in $targets) {
    $dir  = [System.IO.Path]::GetDirectoryName($srcPath)
    $stem = [System.IO.Path]::GetFileNameWithoutExtension($srcPath)
    $outLum = if ($targets.Count -eq 1 -and -not [string]::IsNullOrWhiteSpace($LumOutPath)) { $LumOutPath } else { Join-Path $dir ($stem + "_lum.png") }
    $outShd = if ($targets.Count -eq 1 -and -not [string]::IsNullOrWhiteSpace($ShadowOutPath)) { $ShadowOutPath } else { Join-Path $dir ($stem + "_shadow.png") }

    $srcBmp = [System.Drawing.Bitmap]::FromFile($srcPath)
    try {
        $lumStats = ""; $shdStats = ""
        $lumBmp = [ManosabaLumShadowBuilder]::BuildOfficialWhiteAlpha($srcBmp, $LumContentH, $LumPadPx, $LumDilatePx, $LumBlurRad, $LumBlurPasses, $LumGain, [ref]$lumStats)
        $lumBmp.Save($outLum, [System.Drawing.Imaging.ImageFormat]::Png)
        $lumBmp.Dispose()

        $shdBmp = [ManosabaLumShadowBuilder]::BuildOfficialWhiteAlpha($srcBmp, $ShadowContentH, $ShadowPadPx, 0, $ShadowBlurRad, $ShadowBlurPasses, $ShadowGain, [ref]$shdStats)
        $shdBmp.Save($outShd, [System.Drawing.Imaging.ImageFormat]::Png)
        $shdBmp.Dispose()

        Write-Host ("[OK] {0} ({1}x{2})" -f [System.IO.Path]::GetFileName($srcPath), $srcBmp.Width, $srcBmp.Height)
        Write-Host ("     lum   -> {0} ({1})" -f [System.IO.Path]::GetFileName($outLum), $lumStats)
        Write-Host ("     shd   -> {0} ({1})" -f [System.IO.Path]::GetFileName($outShd), $shdStats)
    } finally {
        $srcBmp.Dispose()
    }
}

Write-Host ("Runtime scales: lumScale = {0:F4} (512/{1}) | shadowScale = {2:F4} (512/{3})" -f (512.0/$LumContentH), $LumContentH, (512.0/$ShadowContentH), $ShadowContentH)
