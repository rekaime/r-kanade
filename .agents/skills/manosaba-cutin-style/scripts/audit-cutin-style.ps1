param(
    [Parameter(Mandatory = $true)]
    [string]$CandidatePath,
    [string]$CandidateName = "Candidate",
    [string]$OfficialEmaPath = "",
    [string]$OfficialHiroPath = "",
    [string]$OutPlatePath = "",
    [switch]$AssumeDarkStageBg
)

Add-Type -AssemblyName System.Drawing

$code = @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class ManosabaStyleGate
{
    public struct StyleReport
    {
        public string Name;
        public double[] BandsY;
        public double SpotlightRatio;
        public double HeadBrightShare;
        public double MidScaleMottle;
        public double HighFreqGrain;
        public double HardEdgeDensity;
        public double SkinWarmth;
        public double MidtoneShare;
        public double FlatInterior;
        // v11.0 Regional Seam & Colored-Ink Diagnostics
        public double ColoredInkPct;
        public double PitchBlackInkPct;
        public double LowerInkPct;
        public double LowerGrad;
        public double PaperGrain;
        public double WaistCliff;
    }

    private static void RgbToHsv(double r, double g, double b, out double h, out double s, out double v)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max; s = max > 1e-6 ? d / max : 0.0;
        if (d < 1e-6) { h = 0; return; }
        if (max == r) h = 60.0 * (((g - b) / d) % 6.0);
        else if (max == g) h = 60.0 * (((b - r) / d) + 2.0);
        else h = 60.0 * (((r - g) / d) + 4.0);
        if (h < 0) h += 360.0;
    }

    public static Bitmap LoadAndOptionalMatte(string path, bool assumeDarkStage)
    {
        Bitmap raw = (Bitmap)Bitmap.FromFile(path);
        int w = raw.Width, h = raw.Height;
        Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst)) g.DrawImage(raw, 0, 0, w, h);
        raw.Dispose();

        BitmapData bd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        byte[] b = new byte[Math.Abs(bd.Stride) * h];
        Marshal.Copy(bd.Scan0, b, 0, b.Length);
        int st = bd.Stride;

        bool hasAlpha = false;
        for (int y = 0; y < h && !hasAlpha; y += 8)
            for (int x = 0; x < w && !hasAlpha; x += 8)
                if (b[y * st + x * 4 + 3] < 240) hasAlpha = true;

        if (!hasAlpha || assumeDarkStage)
        {
            double bgR = b[8 * st + 32 + 2], bgG = b[8 * st + 32 + 1], bgB = b[8 * st + 32];
            bool[] vis = new bool[w * h];
            Queue<int> q = new Queue<int>(w * 4);
            for (int x = 0; x < w; x++) { q.Enqueue(x); vis[x] = true; q.Enqueue((h - 1) * w + x); vis[(h - 1) * w + x] = true; }
            for (int y = 1; y < h - 1; y++) { q.Enqueue(y * w); vis[y * w] = true; q.Enqueue(y * w + w - 1); vis[y * w + w - 1] = true; }
            int[] dx = { -1, 1, 0, 0 }, dy = { 0, 0, -1, 1 };
            while (q.Count > 0)
            {
                int cur = q.Dequeue(), cx = cur % w, cy = cur / w;
                b[cy * st + cx * 4 + 3] = 0;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dx[d], ny = cy + dy[d];
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h) continue;
                    int ni = ny * w + nx;
                    if (vis[ni]) continue;
                    int bi = ny * st + nx * 4;
                    double dist = Math.Abs(b[bi + 2] - bgR) + Math.Abs(b[bi + 1] - bgG) + Math.Abs(b[bi] - bgB);
                    if (dist <= 26.0) { vis[ni] = true; q.Enqueue(ni); }
                }
            }
            Marshal.Copy(b, 0, bd.Scan0, b.Length);
        }
        dst.UnlockBits(bd);
        return dst;
    }

    private static Bitmap CropTightAndResize(Bitmap src, int maxDim)
    {
        int w = src.Width, h = src.Height;
        BitmapData bd = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] buf = new byte[Math.Abs(bd.Stride) * h];
        Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
        int st = bd.Stride;
        src.UnlockBits(bd);
        int x0 = w, y0 = h, x1 = 0, y1 = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (buf[y * st + x * 4 + 3] > 24)
                {
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (y < y0) y0 = y; if (y > y1) y1 = y;
                }
        int cw = Math.Max(1, x1 - x0 + 1), ch = Math.Max(1, y1 - y0 + 1);
        double sc = Math.Min(1.0, maxDim / (double)Math.Max(cw, ch));
        int dw = Math.Max(1, (int)Math.Round(cw * sc)), dh = Math.Max(1, (int)Math.Round(ch * sc));
        Bitmap dst = new Bitmap(dw, dh, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, new Rectangle(0, 0, dw, dh), new Rectangle(x0, y0, cw, ch), GraphicsUnit.Pixel);
        }
        return dst;
    }

    private static float[] BoxBlurMasked(float[] src, bool[] mask, int w, int h, int rad)
    {
        float[] tmp = new float[w * h], dst = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                if (!mask[row + x]) continue;
                float sum = 0; int cnt = 0;
                for (int k = Math.Max(0, x - rad); k <= Math.Min(w - 1, x + rad); k++)
                    if (mask[row + k]) { sum += src[row + k]; cnt++; }
                tmp[row + x] = cnt > 0 ? sum / cnt : src[row + x];
            }
        }
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                int idx = y * w + x;
                if (!mask[idx]) continue;
                float sum = 0; int cnt = 0;
                for (int k = Math.Max(0, y - rad); k <= Math.Min(h - 1, y + rad); k++)
                    if (mask[k * w + x]) { sum += tmp[k * w + x]; cnt++; }
                dst[idx] = cnt > 0 ? sum / cnt : tmp[idx];
            }
        return dst;
    }

    public static StyleReport Analyze(Bitmap matted, string name)
    {
        Bitmap bmp = CropTightAndResize(matted, 512);
        int w = bmp.Width, h = bmp.Height;
        BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] buf = new byte[Math.Abs(bd.Stride) * h];
        Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
        int st = bd.Stride;
        bmp.UnlockBits(bd); bmp.Dispose();

        float[] lum = new float[w * h];
        float[] sat = new float[w * h];
        float[] val = new float[w * h];
        bool[] fg = new bool[w * h];
        double[] bSumY = new double[5]; long[] bCnt = new long[5];
        double[] b8SumV = new double[8]; long[] b8Cnt = new long[8];
        long totBright = 0, topBright = 0, skinCnt = 0, totFg = 0, midFg = 0;
        double skinWarmSum = 0;

        for (int y = 0; y < h; y++)
        {
            int band = Math.Min(4, (y * 5) / h);
            int band8 = Math.Min(7, (y * 8) / h);
            for (int x = 0; x < w; x++)
            {
                int i = y * st + x * 4;
                if (buf[i + 3] < 200) continue;
                int idx = y * w + x;
                fg[idx] = true;
                double r = buf[i + 2] / 255.0, g = buf[i + 1] / 255.0, b = buf[i] / 255.0;
                double yv = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                lum[idx] = (float)yv;
                double hh, ss, vv; RgbToHsv(r, g, b, out hh, out ss, out vv);
                sat[idx] = (float)ss; val[idx] = (float)vv;
                totFg++; if (vv >= 0.30 && vv <= 0.70) midFg++;
                bCnt[band]++; bSumY[band] += yv;
                b8Cnt[band8]++; b8SumV[band8] += vv;
                if (yv > 0.78) { totBright++; if (y < h * 0.36) topBright++; }
                // Restrict skin warmth sampling to pinkish-ivory skin hues (hh<=24 or hh>=325) so golden-blond hair (hh~30..48) does not inflate SkinWarmth!
                if (yv > 0.76 && ss < 0.30 && (hh <= 24 || hh >= 325)) { skinWarmSum += (r - b) * 255.0; skinCnt++; }
            }
        }

        float[] blur2 = BoxBlurMasked(lum, fg, w, h, 2);
        float[] blur12 = BoxBlurMasked(lum, fg, w, h, 12);
        double hiSum = 0, midSum = 0; long texCnt = 0, hardEdges = 0, edgeTot = 0, flatCnt = 0;
        long inkTot = 0, inkCol = 0, inkPitchBlk = 0, lowTot = 0, lowInk = 0, grainCnt = 0;
        double lowGradSum = 0, grainSum = 0;
        int lowerYStart = (int)(h * 0.58);

        for (int y = 2; y < h - 2; y++)
            for (int x = 2; x < w - 2; x++)
            {
                int idx = y * w + x;
                if (!fg[idx] || !fg[idx - 1] || !fg[idx + 1] || !fg[idx - w] || !fg[idx + w]) continue;
                double grad = Math.Sqrt(Math.Pow(lum[idx + 1] - lum[idx - 1], 2) + Math.Pow(lum[idx + w] - lum[idx - w], 2));
                edgeTot++;
                if (grad > 0.20) hardEdges++;
                if (grad < 0.024) flatCnt++;
                if (lum[idx] > 0.14 && lum[idx] < 0.84 && grad < 0.14)
                {
                    hiSum += Math.Pow(lum[idx] - blur2[idx], 2);
                    midSum += Math.Pow(blur2[idx] - blur12[idx], 2);
                    texCnt++;
                }
                if (grad < 0.035 && val[idx] > 0.12f && val[idx] < 0.92f)
                {
                    double avg4 = 0.25 * (lum[idx - 1] + lum[idx + 1] + lum[idx - w] + lum[idx + w]);
                    grainSum += Math.Abs(lum[idx] - avg4);
                    grainCnt++;
                }
                bool isInk = false;
                if (fg[idx - 2] && fg[idx + 2] && fg[idx - 2 * w] && fg[idx + 2 * w])
                {
                    double maxNb = Math.Max(Math.Max(lum[idx - 2], lum[idx + 2]), Math.Max(lum[idx - 2 * w], lum[idx + 2 * w]));
                    if (lum[idx] < 0.40f && (maxNb - lum[idx]) >= 0.20)
                    {
                        isInk = true;
                        inkTot++;
                        if (sat[idx] >= 0.35f && val[idx] >= 0.18f) inkCol++;
                        if (val[idx] < 0.14f) inkPitchBlk++;
                    }
                }
                if (y >= lowerYStart)
                {
                    lowTot++;
                    lowGradSum += grad;
                    if (isInk) lowInk++;
                }
            }

        StyleReport rep = new StyleReport();
        rep.Name = name;
        rep.BandsY = new double[5];
        for (int k = 0; k < 5; k++) rep.BandsY[k] = bSumY[k] / Math.Max(1, bCnt[k]);
        double lowerY = (rep.BandsY[2] + rep.BandsY[3] + rep.BandsY[4]) / 3.0;
        rep.SpotlightRatio = rep.BandsY[0] / Math.Max(0.05, lowerY);
        rep.HeadBrightShare = 100.0 * topBright / Math.Max(1, totBright);
        rep.HighFreqGrain = Math.Sqrt(hiSum / Math.Max(1, texCnt)) * 255.0;
        rep.MidScaleMottle = Math.Sqrt(midSum / Math.Max(1, texCnt)) * 255.0;
        rep.HardEdgeDensity = 100.0 * hardEdges / Math.Max(1, edgeTot);
        rep.SkinWarmth = skinWarmSum / Math.Max(1, skinCnt);
        rep.MidtoneShare = 100.0 * midFg / Math.Max(1, totFg);
        rep.FlatInterior = 100.0 * flatCnt / Math.Max(1, edgeTot);
        rep.ColoredInkPct = 100.0 * inkCol / Math.Max(1, inkTot);
        rep.PitchBlackInkPct = 100.0 * inkPitchBlk / Math.Max(1, inkTot);
        rep.LowerInkPct = 100.0 * lowInk / Math.Max(1, lowTot);
        rep.LowerGrad = lowGradSum / Math.Max(1, lowTot);
        rep.PaperGrain = grainSum / Math.Max(1, grainCnt);
        double b5 = b8SumV[4] / Math.Max(1, b8Cnt[4]);
        double b6 = b8SumV[5] / Math.Max(1, b8Cnt[5]);
        rep.WaistCliff = Math.Max(0.0, b5 - b6);
        return rep;
    }

    public static Bitmap RenderNotan3Tier(Bitmap matted)
    {
        Bitmap bmp = CropTightAndResize(matted, 512);
        int w = bmp.Width, h = bmp.Height;
        Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        BitmapData sbd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData dbd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        byte[] sb = new byte[Math.Abs(sbd.Stride) * h], db = new byte[Math.Abs(dbd.Stride) * h];
        Marshal.Copy(sbd.Scan0, sb, 0, sb.Length);
        int ss = sbd.Stride, ds = dbd.Stride;
        bmp.UnlockBits(sbd); bmp.Dispose();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int si = y * ss + x * 4, di = y * ds + x * 4;
                if (sb[si + 3] < 40) { db[di] = 36; db[di + 1] = 26; db[di + 2] = 22; db[di + 3] = 255; continue; }
                double lum = (0.2126 * sb[si + 2] + 0.7152 * sb[si + 1] + 0.0722 * sb[si]) / 255.0;
                if (lum > 0.76) { db[di] = 255; db[di + 1] = 248; db[di + 2] = 250; db[di + 3] = 255; }
                else if (lum > 0.28) { db[di] = 155; db[di + 1] = 136; db[di + 2] = 128; db[di + 3] = 255; }
                else { db[di] = 26; db[di + 1] = 15; db[di + 2] = 14; db[di + 3] = 255; }
            }
        Marshal.Copy(db, 0, dbd.Scan0, db.Length);
        dst.UnlockBits(dbd);
        return dst;
    }
}
"@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

function Format-Rep($r) {
    return ("{0,-22} | BandsY=[{1:F2},{2:F2},{3:F2},{4:F2},{5:F2}] | Spot={6:F2}x | HeadBright={7:F1}% | HardEdge={8:F1}% | Skin(R-B)={9:F1} | Mid={10:F1}% | Flat={11:F1}% | ColInk={12:F1}% PitchBlk={13:F1}% LowInk={14:F1}% LowGrad={15:F3} Grain={16:F4} Cliff={17:F2}" -f `
        $r.Name, $r.BandsY[0], $r.BandsY[1], $r.BandsY[2], $r.BandsY[3], $r.BandsY[4], `
        $r.SpotlightRatio, $r.HeadBrightShare, $r.HardEdgeDensity, $r.SkinWarmth, $r.MidtoneShare, $r.FlatInterior, `
        $r.ColoredInkPct, $r.PitchBlackInkPct, $r.LowerInkPct, $r.LowerGrad, $r.PaperGrain, $r.WaistCliff)
}

$entries = @()
if ($OfficialEmaPath -and (Test-Path $OfficialEmaPath)) {
    $b = [ManosabaStyleGate]::LoadAndOptionalMatte($OfficialEmaPath, $false)
    $entries += ,@("Official_Ema", $b, ([ManosabaStyleGate]::Analyze($b, "Official_Ema")))
}
if ($OfficialHiroPath -and (Test-Path $OfficialHiroPath)) {
    $b = [ManosabaStyleGate]::LoadAndOptionalMatte($OfficialHiroPath, $false)
    $entries += ,@("Official_Hiro", $b, ([ManosabaStyleGate]::Analyze($b, "Official_Hiro")))
}
$candBmp = [ManosabaStyleGate]::LoadAndOptionalMatte($CandidatePath, [bool]$AssumeDarkStageBg)
$candRep = [ManosabaStyleGate]::Analyze($candBmp, $CandidateName)
$entries += ,@($CandidateName, $candBmp, $candRep)

foreach ($e in $entries) { Write-Output (Format-Rep $e[2]) }

# Automated Style Gate Verdicts on Candidate
$vHead  = if ($candRep.HeadBrightShare -ge 75.0) { "PASS" } else { "FAIL (<75%: lower body stealing spotlight!)" }
$vSpot  = if ($candRep.SpotlightRatio -ge 1.90) { "PASS" } elseif ($candRep.SpotlightRatio -ge 1.50) { "WARN (needs gentle post-Notan twilight wash to reach >=2.0x)" } else { "FAIL (<1.50x: flat daylight value distribution!)" }
$vEdge  = if ($candRep.HardEdgeDensity -le 19.5) { "PASS" } else { "FAIL (>19.5%: hard modern cel-anime lineart!)" }
$vSkin  = if ($candRep.SkinWarmth -ge 12.0 -and $candRep.SkinWarmth -le 21.5) { "PASS" } else { "WARN/FAIL (outside cool porcelain [12..21.5]!)" }
$vCInk  = if ([Math]::Round($candRep.ColoredInkPct, 1) -ge 39.0 -and [Math]::Round($candRep.PitchBlackInkPct, 1) -le 38.5) { "PASS" } else { "WARN (pitch-black/under-colored linework vs official Ema/Hiro!)" }
$vLow   = if ([Math]::Round($candRep.LowerInkPct, 1) -le 6.0 -and [Math]::Round($candRep.LowerGrad, 3) -le 0.060) { "PASS" } else { "WARN (below-waist lineart/folds too sharp; apply Lower-Body Dissolution!)" }
$vCliff = if ([Math]::Round($candRep.WaistCliff, 2) -le 0.22) { "PASS" } else { "WARN (>0.22: abrupt B5->B6 waist-to-skirt brightness cliff!)" }

Write-Output "--- AUTOMATED MANOSABA STYLE GATE ($CandidateName) ---"
Write-Output ("  [1] HeadBrightShare ({0:F1}% >= 75%)  : {1}" -f $candRep.HeadBrightShare, $vHead)
Write-Output ("  [2] SpotlightRatio  ({0:F2}x >= 1.90x): {1}" -f $candRep.SpotlightRatio, $vSpot)
Write-Output ("  [3] HardEdgeDensity ({0:F1}% <= 19.5%): {1}" -f $candRep.HardEdgeDensity, $vEdge)
Write-Output ("  [4] SkinWarmth R-B  ({0:F1} in 12..21): {1}" -f $candRep.SkinWarmth, $vSkin)
Write-Output ("  [5] ColoredInk / Blk({0:F1}% / {1:F1}%) : {2}" -f $candRep.ColoredInkPct, $candRep.PitchBlackInkPct, $vCInk)
Write-Output ("  [6] LowerDissolve   (Ink={0:F1}% G={1:F3}): {2}" -f $candRep.LowerInkPct, $candRep.LowerGrad, $vLow)
Write-Output ("  [7] WaistCliff B5->6(Δ={0:F2} <=0.22) : {1}" -f $candRep.WaistCliff, $vCliff)

if ($OutPlatePath) {
    $n = $entries.Count; $cw = 380; $ch = 400; $gap = 10
    $plate = New-Object System.Drawing.Bitmap(($cw * $n + $gap * ($n + 1)), ($ch * 2 + $gap * 3 + 64), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($plate)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::FromArgb(255, 14, 17, 28))
    $fT = New-Object System.Drawing.Font("Microsoft YaHei UI", 11, [System.Drawing.FontStyle]::Bold)
    $fS = New-Object System.Drawing.Font("Consolas", 9, [System.Drawing.FontStyle]::Regular)
    $brW = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $brD = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 185, 195, 220))
    for ($i = 0; $i -lt $n; $i++) {
        $x = $gap + $i * ($cw + $gap); $y1 = $gap; $y2 = $y1 + $ch + $gap; $y3 = $y2 + $ch + $gap
        $bmp = $entries[$i][1]; $rep = $entries[$i][2]
        $brC = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 20, 26, 44))
        $g.FillRectangle($brC, $x, $y1, $cw, $ch); $g.FillRectangle($brC, $x, $y2, $cw, $ch); $g.FillRectangle($brC, $x, $y3, $cw, 54)
        $brC.Dispose()
        $sc = [Math]::Min(($cw - 16) / [double]$bmp.Width, ($ch - 40) / [double]$bmp.Height)
        $dw = [int]($bmp.Width * $sc); $dh = [int]($bmp.Height * $sc)
        $g.DrawImage($bmp, [int]($x + ($cw - $dw) / 2), [int]($y1 + 34 + ($ch - 40 - $dh) / 2), $dw, $dh)
        $g.DrawString($rep.Name, $fT, $brW, $x + 10, $y1 + 8)
        $notan = [ManosabaStyleGate]::RenderNotan3Tier($bmp)
        $scN = [Math]::Min(($cw - 16) / [double]$notan.Width, ($ch - 40) / [double]$notan.Height)
        $nw = [int]($notan.Width * $scN); $nh = [int]($notan.Height * $scN)
        $g.DrawImage($notan, [int]($x + ($cw - $nw) / 2), [int]($y2 + 34 + ($ch - 40 - $nh) / 2), $nw, $nh)
        $notan.Dispose()
        $g.DrawString(("3-Tier Notan | HeadBright={0:F0}%" -f $rep.HeadBrightShare), $fS, $brW, $x + 10, $y2 + 8)
        $g.DrawString(("Spot={0:F2}x HardEdge={1:F1}% Skin={2:F1}" -f $rep.SpotlightRatio, $rep.HardEdgeDensity, $rep.SkinWarmth), $fS, $brW, $x + 10, $y3 + 8)
        $g.DrawString(("Bands=[{0:F2},{1:F2},{2:F2},{3:F2},{4:F2}]" -f $rep.BandsY[0], $rep.BandsY[1], $rep.BandsY[2], $rep.BandsY[3], $rep.BandsY[4]), $fS, $brD, $x + 10, $y3 + 28)
    }
    $g.Dispose(); $fT.Dispose(); $fS.Dispose(); $brW.Dispose(); $brD.Dispose()
    $dir = Split-Path $OutPlatePath -Parent
    if ($dir) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $plate.Save($OutPlatePath, [System.Drawing.Imaging.ImageFormat]::Png)
    $plate.Dispose()
    Write-Output "Saved audit plate: $OutPlatePath"
}

foreach ($e in $entries) { $e[1].Dispose() }
