param(
    [string]$PortraitPath = "",
    [string]$SecondPortraitPath = "",
    [string]$Directory = "",
    [string]$LumOutPath = "",
    [string]$ShadowOutPath = "",
    [switch]$LumOnly,
    [switch]$AlignMod4,
    # Official-spec zero-plateau optical *_lum.png defaults (v12.1 Option A1 — aligned to CutIN_Ema2):
    # Total height = LumContentH + 2 * LumPadPx = 512px; runtime lumScale = 512 / LumContentH = 1.0847x
    # Zero morphological disk dilation + dual-band Gaussian (tight inner rim + wide atmospheric tail)
    [int]$LumContentH = 472,
    [int]$LumPadPx = 20,
    [int]$LumTargetW = 0,
    [int]$LumTargetH = 0,
    [double]$PortraitWorldW = 0,
    [double]$PortraitWorldH = 0,
    [double]$LumWorldW = 0,
    [double]$LumWorldH = 0,
    [double]$LumSigmaTight = 2.0,
    [double]$LumSigmaWide = 5.2,
    [double]$LumWeightTight = 0.52,
    [double]$LumGain = 1.85,
    [double]$LumGamma = 1.38,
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

    private static double[] GaussianBlur(double[] src, int w, int h, double sigma)
    {
        int rad = Math.Max(1, (int)Math.Ceiling(sigma * 3.0));
        double[] k = new double[rad * 2 + 1];
        double sum = 0;
        double inv2s2 = 1.0 / (2.0 * sigma * sigma);
        for (int i = -rad; i <= rad; i++)
        {
            double v = Math.Exp(-(i * i) * inv2s2);
            k[i + rad] = v;
            sum += v;
        }
        for (int i = 0; i < k.Length; i++) k[i] /= sum;

        double[] tmp = new double[w * h];
        for (int y = 0; y < h; y++)
        {
            int ro = y * w;
            for (int x = 0; x < w; x++)
            {
                double acc = 0;
                for (int i = -rad; i <= rad; i++)
                {
                    int xx = x + i;
                    if (xx < 0) xx = 0; else if (xx >= w) xx = w - 1;
                    acc += src[ro + xx] * k[i + rad];
                }
                tmp[ro + x] = acc;
            }
        }

        double[] dst = new double[w * h];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                double acc = 0;
                for (int i = -rad; i <= rad; i++)
                {
                    int yy = y + i;
                    if (yy < 0) yy = 0; else if (yy >= h) yy = h - 1;
                    acc += tmp[yy * w + x] * k[i + rad];
                }
                dst[y * w + x] = acc;
            }
        }
        return dst;
    }

    private static byte[] LockRead(Bitmap bmp, out int stride)
    {
        BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        stride = bd.Stride;
        byte[] buf = new byte[Math.Abs(stride) * bmp.Height];
        Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
        bmp.UnlockBits(bd);
        return buf;
    }

    /// <summary>
    /// Derives a zero-plateau dual-band Gaussian optical glow mask (*_lum.png) directly from matted portrait alpha:
    /// - Zero morphological dilation so delicate hair/ribbon/lace cutouts stay breathable (no neon sticker outline!)
    /// - Dual-band Gaussian (sigmaTight=2.0 + sigmaWide=5.2) with smooth power shoulder (gain=1.85, gamma=1.38)
    ///   producing a 0px hard plateau and seamless optical falloff matching official CutIN_Ema2.
    /// </summary>
    public static Bitmap BuildOpticalLum(
        Bitmap srcA,
        Bitmap srcB,
        int contentH,
        int padPx,
        int targetW,
        int targetH,
        double portraitWorldW,
        double portraitWorldH,
        double lumWorldW,
        double lumWorldH,
        bool alignMod4,
        double sigmaTight,
        double sigmaWide,
        double wTight,
        double gain,
        double gamma,
        out string stats)
    {
        int w, h;
        double pwPx, phPx;

        if (targetW > 0 && targetH > 0 && portraitWorldW > 0 && portraitWorldH > 0 && lumWorldW > 0 && lumWorldH > 0)
        {
            w = targetW;
            h = targetH;
            pwPx = (portraitWorldW / lumWorldW) * w;
            phPx = (portraitWorldH / lumWorldH) * h;
        }
        else
        {
            double sc = contentH / (double)srcA.Height;
            pwPx = Math.Max(1.0, Math.Round(srcA.Width * sc));
            phPx = contentH;
            w = (int)Math.Round(pwPx) + padPx * 2;
            h = contentH + padPx * 2;
            if (alignMod4)
            {
                w = ((w + 3) / 4) * 4;
                h = ((h + 3) / 4) * 4;
            }
        }

        float x0 = (float)((w - pwPx) * 0.5);
        float y0 = (float)((h - phPx) * 0.5);

        double[] m = new double[w * h];
        using (Bitmap maskA = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(maskA))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(srcA, x0, y0, (float)pwPx, (float)phPx);
            }
            int stA; byte[] bufA = LockRead(maskA, out stA);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    m[y * w + x] = bufA[y * stA + x * 4 + 3] / 255.0;
        }

        if (srcB != null)
        {
            using (Bitmap maskB = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(maskB))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(srcB, x0, y0, (float)pwPx, (float)phPx);
                }
                int stB; byte[] bufB = LockRead(maskB, out stB);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double vb = bufB[y * stB + x * 4 + 3] / 255.0;
                        if (vb > m[y * w + x]) m[y * w + x] = vb;
                    }
            }
        }

        double[] gTight = GaussianBlur(m, w, h, sigmaTight);
        double[] gWide = GaussianBlur(m, w, h, sigmaWide);
        double wWide = 1.0 - wTight;

        Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        BitmapData dbd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        int ds = dbd.Stride;
        byte[] dbuf = new byte[Math.Abs(ds) * h];

        int aGt0 = 0, aGt128 = 0, aGt240 = 0, outSoft = 0, outHard = 0;
        double aSum = 0;
        for (int y = 0; y < h; y++)
        {
            int row = y * ds;
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                double raw = wTight * gTight[i] + wWide * gWide[i];
                double aVal = Math.Pow(Clamp01(raw * gain), gamma);
                // Keep silhouette interior sealed under anti-aliased portrait rim (zero edge seam)
                if (m[i] > aVal) aVal = Math.Max(aVal, m[i] * 0.92);
                byte a = (byte)Math.Round(Clamp01(aVal) * 255.0);
                int idx = row + x * 4;
                if (a == 0)
                {
                    dbuf[idx] = 0; dbuf[idx + 1] = 0; dbuf[idx + 2] = 0; dbuf[idx + 3] = 0;
                }
                else
                {
                    dbuf[idx] = 255; dbuf[idx + 1] = 255; dbuf[idx + 2] = 255; dbuf[idx + 3] = a;
                    aGt0++; aSum += a;
                    if (a >= 128) aGt128++;
                    if (a >= 240) aGt240++;
                    if (m[i] < 0.5)
                    {
                        if (a >= 217) outHard++;
                        else if (a >= 13) outSoft++;
                    }
                }
            }
        }
        Marshal.Copy(dbuf, 0, dbd.Scan0, dbuf.Length);
        dst.UnlockBits(dbd);

        stats = string.Format("{0}x{1} | MeanA={2:F0} | A>=128={3:F1}% | OutHard(>=85%)={4}px | OutSoft={5}px",
            w, h, aGt0 > 0 ? aSum / aGt0 : 0.0, 100.0 * aGt128 / (w * h), outHard, outSoft);
        return dst;
    }

    /// <summary>
    /// Derives an official-spec Manosaba Cut-In crisp graphic drop-shadow mask (*_shadow.png):
    /// zero dilation + 1px anti-aliased crisp silhouette (r=1, 1 pass) -> MeanA ~ 235-244.
    /// </summary>
    public static Bitmap BuildCrispShadow(
        Bitmap tightSrc,
        int contentH,
        int padPx,
        int blurRad,
        int passes,
        double gain,
        bool alignMod4,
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
        if (alignMod4)
        {
            w = ((w + 3) / 4) * 4;
            h = ((h + 3) / 4) * 4;
        }
        int ox = (w - sw) / 2;
        int oy = (h - sh) / 2;
        double[] aBuf = new double[w * h];

        int ss; byte[] sbuf = LockRead(scaled, out ss);
        scaled.Dispose();

        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
                aBuf[(y + oy) * w + (x + ox)] = sbuf[y * ss + x * 4 + 3] / 255.0;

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
                if (a == 0)
                {
                    dbuf[idx] = 0; dbuf[idx + 1] = 0; dbuf[idx + 2] = 0; dbuf[idx + 3] = 0;
                }
                else
                {
                    dbuf[idx] = 255; dbuf[idx + 1] = 255; dbuf[idx + 2] = 255; dbuf[idx + 3] = a;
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
    $srcBmp2 = $null
    if ($targets.Count -eq 1 -and -not [string]::IsNullOrWhiteSpace($SecondPortraitPath)) {
        $srcBmp2 = [System.Drawing.Bitmap]::FromFile((Resolve-Path $SecondPortraitPath).Path)
    }
    try {
        $lumStats = ""; $shdStats = ""
        $lumBmp = [ManosabaLumShadowBuilder]::BuildOpticalLum(
            $srcBmp, $srcBmp2, $LumContentH, $LumPadPx,
            $LumTargetW, $LumTargetH, $PortraitWorldW, $PortraitWorldH, $LumWorldW, $LumWorldH,
            [bool]$AlignMod4, $LumSigmaTight, $LumSigmaWide, $LumWeightTight, $LumGain, $LumGamma, [ref]$lumStats)
        $lumBmp.Save($outLum, [System.Drawing.Imaging.ImageFormat]::Png)
        $lumBmp.Dispose()

        Write-Host ("[OK] {0} ({1}x{2})" -f [System.IO.Path]::GetFileName($srcPath), $srcBmp.Width, $srcBmp.Height)
        Write-Host ("     lum   -> {0} ({1})" -f [System.IO.Path]::GetFileName($outLum), $lumStats)

        if (-not $LumOnly) {
            $shdBmp = [ManosabaLumShadowBuilder]::BuildCrispShadow(
                $srcBmp, $ShadowContentH, $ShadowPadPx, $ShadowBlurRad, $ShadowBlurPasses, $ShadowGain, [bool]$AlignMod4, [ref]$shdStats)
            $shdBmp.Save($outShd, [System.Drawing.Imaging.ImageFormat]::Png)
            $shdBmp.Dispose()
            Write-Host ("     shd   -> {0} ({1})" -f [System.IO.Path]::GetFileName($outShd), $shdStats)
        }
    } finally {
        $srcBmp.Dispose()
        if ($null -ne $srcBmp2) { $srcBmp2.Dispose() }
    }
}

Write-Host ("Runtime scales: lumScale = {0:F4} (512/{1}) | shadowScale = {2:F4} (512/{3})" -f (512.0/$LumContentH), $LumContentH, (512.0/$ShadowContentH), $ShadowContentH)
