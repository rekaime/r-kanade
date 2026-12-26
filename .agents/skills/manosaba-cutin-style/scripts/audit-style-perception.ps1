param(
    [Parameter(Mandatory = $true)]
    [string]$CandidatePath,
    [string]$CandidateName = "Candidate",
    [double]$EyeLX = 0, [double]$EyeLY = 0, [double]$EyeRX = 0, [double]$EyeRY = 0,
    [string]$OfficialEmaPath = "",
    [string]$OfficialHiroPath = "",
    [string]$OutBoardPath = ""
)

$ErrorActionPreference = "Stop"
if (!(Test-Path $CandidatePath)) { throw "CandidatePath not found: $CandidatePath" }

Add-Type -AssemblyName System.Drawing

$code = @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class ManosabaPerceptionAudit
{
    public struct Report
    {
        public string Name;
        public int ShapeCount;
        public double Top3RestPct;
        public double LRAsym;
        public double DirAngleDeg;
        public double KeyX, KeyY, ShdX, ShdY;
        public double ClosedInkPct;
        public double SoftEdgeShare;
        public double FocusHardPct;
        public double SecHardPct;
        public double LostFoundRatio;
        public double ForeheadDrop;
        public double CheekMistPct;
        public double FaceCalmPct;
    }

    private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }

    private static Bitmap CropTightNormalize(Bitmap src, int normH)
    {
        int w = src.Width, h = src.Height;
        var bd = src.LockBits(new Rectangle(0,0,w,h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int st = bd.Stride; byte[] buf = new byte[Math.Abs(st)*h]; Marshal.Copy(bd.Scan0, buf, 0, buf.Length); src.UnlockBits(bd);
        int x0 = w, y0 = h, x1 = 0, y1 = 0;
        for (int y = 0; y < h; y++) {
            int row = y * st;
            for (int x = 0; x < w; x++) {
                if (buf[row + x*4 + 3] > 24) {
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (y < y0) y0 = y; if (y > y1) y1 = y;
                }
            }
        }
        int cw = Math.Max(1, x1 - x0 + 1), ch = Math.Max(1, y1 - y0 + 1);
        double scale = normH / (double)ch;
        int dw = Math.Max(1, (int)Math.Round(cw * scale));
        Bitmap dst = new Bitmap(dw, normH, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst)) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, new Rectangle(0,0,dw,normH), new Rectangle(x0,y0,cw,ch), GraphicsUnit.Pixel);
        }
        return dst;
    }

    private static double[] BoxBlurMasked(double[] src, bool[] fg, int w, int h, int rad, int passes)
    {
        double[] cur = (double[])src.Clone(), tmp = new double[w * h];
        for (int p = 0; p < passes; p++) {
            for (int y = 0; y < h; y++) {
                int row = y * w;
                for (int x = 0; x < w; x++) {
                    if (!fg[row + x]) continue;
                    double s = 0; int c = 0;
                    for (int k = Math.Max(0, x - rad); k <= Math.Min(w - 1, x + rad); k++)
                        if (fg[row + k]) { s += cur[row + k]; c++; }
                    tmp[row + x] = c > 0 ? s / c : cur[row + x];
                }
            }
            for (int x = 0; x < w; x++) {
                for (int y = 0; y < h; y++) {
                    int id = y * w + x;
                    if (!fg[id]) continue;
                    double s = 0; int c = 0;
                    for (int k = Math.Max(0, y - rad); k <= Math.Min(h - 1, y + rad); k++)
                        if (fg[k * w + x]) { s += tmp[k * w + x]; c++; }
                    cur[id] = c > 0 ? s / c : tmp[id];
                }
            }
        }
        return cur;
    }

    public static void Analyze(
        Bitmap src, string name,
        double eyeLX, double eyeLY, double eyeRX, double eyeRY,
        out Bitmap row1Squint, out Bitmap row2Edges, out Bitmap row3Face, out Bitmap row3FaceGray, out Report rep)
    {
        rep = new Report(); rep.Name = name;
        Bitmap norm = CropTightNormalize(src, 460);
        int w = norm.Width, h = norm.Height;
        var bd = norm.LockBits(new Rectangle(0,0,w,h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int st = bd.Stride; byte[] buf = new byte[Math.Abs(st)*h]; Marshal.Copy(bd.Scan0, buf, 0, buf.Length); norm.UnlockBits(bd);

        double[] lum = new double[w*h], rr = new double[w*h], gg = new double[w*h], bb = new double[w*h];
        bool[] fg = new bool[w*h];
        int fgTot = 0;
        double litW = 0, litX = 0, litY = 0, dkW = 0, dkX = 0, dkY = 0;
        double leftSum = 0, rightSum = 0; int leftN = 0, rightN = 0;

        for (int y = 0; y < h; y++) {
            int row = y * st;
            for (int x = 0; x < w; x++) {
                int i = row + x*4, id = y*w + x;
                if (buf[i+3] < 160) continue;
                fg[id] = true; fgTot++;
                double r = buf[i+2]/255.0, g = buf[i+1]/255.0, b = buf[i]/255.0;
                rr[id] = r; gg[id] = g; bb[id] = b;
                double yv = 0.2126*r + 0.7152*g + 0.0722*b;
                lum[id] = yv;
                if (yv > 0.55) { double wt = yv - 0.50; litW += wt; litX += x*wt; litY += y*wt; }
                if (yv < 0.22) { double wt = 0.25 - yv; dkW += wt; dkX += x*wt; dkY += y*wt; }
            }
        }
        for (int y = (int)(h*0.15); y < (int)(h*0.78); y++) {
            int rx0 = w, rx1 = 0;
            for (int x = 0; x < w; x++) if (fg[y*w+x]) { if (x < rx0) rx0 = x; if (x > rx1) rx1 = x; }
            if (rx1 - rx0 < 20) continue;
            int midX = (rx0 + rx1) / 2;
            for (int x = rx0; x <= rx1; x++) {
                if (!fg[y*w+x]) continue;
                if (x < midX) { leftSum += lum[y*w+x]; leftN++; } else { rightSum += lum[y*w+x]; rightN++; }
            }
        }
        rep.LRAsym = Math.Abs((leftSum / Math.Max(1, leftN)) - (rightSum / Math.Max(1, rightN)));
        rep.KeyX = litW > 0 ? litX / litW : w * 0.5;
        rep.KeyY = litW > 0 ? litY / litW : h * 0.25;
        rep.ShdX = dkW > 0 ? dkX / dkW : w * 0.5;
        rep.ShdY = dkW > 0 ? dkY / dkW : h * 0.75;
        rep.DirAngleDeg = Math.Atan2(rep.ShdY - rep.KeyY, rep.ShdX - rep.KeyX) * 180.0 / Math.PI;

        // Auto focal box centered around bright upper-body centroid (upper 45% focal region)
        Rectangle focusRect = new Rectangle(
            Math.Max(0, (int)(rep.KeyX - w * 0.27)),
            Math.Max(0, (int)(rep.KeyY - h * 0.14)),
            (int)(w * 0.54),
            (int)(h * 0.38));

        double[] blur4  = BoxBlurMasked(lum, fg, w, h, 4, 2);
        double[] blur10 = BoxBlurMasked(lum, fg, w, h, 9, 2);
        int[] tier = new int[w*h];
        for (int i = 0; i < w*h; i++) {
            if (!fg[i]) { tier[i] = -1; continue; }
            double v = blur4[i];
            tier[i] = v < 0.19 ? 0 : (v < 0.44 ? 1 : (v < 0.70 ? 2 : 3));
        }
        bool[] vis = new bool[w*h];
        var compSizes = new List<int>();
        var q = new Queue<int>();
        int[] dx4 = { -1, 1, 0, 0 }, dy4 = { 0, 0, -1, 1 };
        int minArea = Math.Max(18, (int)(fgTot * 0.0025));
        for (int i = 0; i < w*h; i++) {
            if (!fg[i] || vis[i]) continue;
            int t = tier[i], cnt = 0; vis[i] = true; q.Enqueue(i);
            while (q.Count > 0) {
                int cur = q.Dequeue(); cnt++;
                int cx = cur % w, cy = cur / w;
                for (int d = 0; d < 4; d++) {
                    int nx = cx + dx4[d], ny = cy + dy4[d];
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h) continue;
                    int ni = ny * w + nx;
                    if (!vis[ni] && fg[ni] && tier[ni] == t) { vis[ni] = true; q.Enqueue(ni); }
                }
            }
            if (cnt >= minArea) compSizes.Add(cnt);
        }
        compSizes.Sort((a, b) => b.CompareTo(a));
        rep.ShapeCount = compSizes.Count;
        int top3 = 0; for (int k = 0; k < Math.Min(3, compSizes.Count); k++) top3 += compSizes[k];
        rep.Top3RestPct = 100.0 * top3 / Math.Max(1, fgTot);

        row1Squint = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        var b1 = row1Squint.LockBits(new Rectangle(0,0,w,h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        int s1 = b1.Stride; byte[] o1 = new byte[Math.Abs(s1)*h];
        for (int y = 0; y < h; y++) {
            int row = y * s1;
            for (int x = 0; x < w; x++) {
                int id = y*w + x, oi = row + x*3;
                if (!fg[id]) { o1[oi]=26; o1[oi+1]=20; o1[oi+2]=16; continue; }
                double v = blur10[id];
                bool isContour = (x>0 && fg[id-1] && tier[id]!=tier[id-1]) || (y>0 && fg[id-w] && tier[id]!=tier[id-w]);
                byte gval = (byte)Math.Round(Clamp(v, 0, 1) * 255.0);
                if (isContour) {
                    o1[oi] = (byte)Math.Min(255, gval/2 + 125); o1[oi+1] = (byte)Math.Min(255, gval/2 + 95); o1[oi+2] = (byte)Math.Min(255, gval/2 + 40);
                } else { o1[oi] = gval; o1[oi+1] = gval; o1[oi+2] = gval; }
            }
        }
        Marshal.Copy(o1, 0, b1.Scan0, o1.Length); row1Squint.UnlockBits(b1);
        using (Graphics g = Graphics.FromImage(row1Squint)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var penA = new Pen(Color.FromArgb(245, 255, 200, 40), 3.0f)) {
                penA.CustomEndCap = new AdjustableArrowCap(5, 6);
                g.DrawLine(penA, (float)rep.KeyX, (float)rep.KeyY, (float)rep.ShdX, (float)rep.ShdY);
            }
            g.FillEllipse(Brushes.White, (float)rep.KeyX - 5, (float)rep.KeyY - 5, 10, 10);
            g.DrawEllipse(new Pen(Color.Gold, 2), (float)rep.KeyX - 5, (float)rep.KeyY - 5, 10, 10);
        }

        row2Edges = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        var b2 = row2Edges.LockBits(new Rectangle(0,0,w,h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        int s2 = b2.Stride; byte[] o2 = new byte[Math.Abs(s2)*h];
        int hardN = 0, softN = 0, focTot = 0, focHard = 0, secTot = 0, secHard = 0;
        for (int y = 2; y < h - 2; y++) {
            int row = y * s2;
            for (int x = 2; x < w - 2; x++) {
                int id = y*w + x, oi = row + x*3;
                if (!fg[id]) { o2[oi]=18; o2[oi+1]=14; o2[oi+2]=11; continue; }
                bool isOuter = !fg[id-2] || !fg[id+2] || !fg[id-2*w] || !fg[id+2*w];
                if (isOuter) { o2[oi]=65; o2[oi+1]=55; o2[oi+2]=50; continue; }
                double gx = lum[id+1] - lum[id-1], gy = lum[id+w] - lum[id-w];
                double gmag = Math.Sqrt(gx*gx + gy*gy);
                double crg = Math.Sqrt(Math.Pow(rr[id+1]-rr[id-1],2)+Math.Pow(gg[id+1]-gg[id-1],2)+Math.Pow(bb[id+1]-bb[id-1],2) +
                                       Math.Pow(rr[id+w]-rr[id-w],2)+Math.Pow(gg[id+w]-gg[id-w],2)+Math.Pow(bb[id+w]-bb[id-w],2));
                double maxNb = Math.Max(Math.Max(lum[id-2], lum[id+2]), Math.Max(lum[id-2*w], lum[id+2*w]));
                double dip = maxNb - lum[id];
                bool isHardInk = (lum[id] < 0.44 && dip >= 0.16 && gmag >= 0.08);
                bool isSoftEdge = (!isHardInk && (gmag >= 0.055 || crg >= 0.11));
                bool inFocus = (x >= focusRect.X && x <= focusRect.Right && y >= focusRect.Y && y <= focusRect.Bottom);
                if (inFocus) { focTot++; if (isHardInk) focHard++; } else { secTot++; if (isHardInk) secHard++; }
                if (isHardInk) {
                    hardN++; double intensity = Clamp((dip - 0.14) / 0.35, 0.45, 1.0);
                    o2[oi]=(byte)(40+40*intensity); o2[oi+1]=(byte)(85+155*intensity); o2[oi+2]=(byte)(220+35*intensity);
                } else if (isSoftEdge) {
                    softN++; double intensity = Clamp(crg / 0.35, 0.35, 1.0);
                    o2[oi]=(byte)(150+100*intensity); o2[oi+1]=(byte)(95+110*intensity); o2[oi+2]=(byte)(15+30*intensity);
                } else { o2[oi]=24; o2[oi+1]=19; o2[oi+2]=16; }
            }
        }
        Marshal.Copy(o2, 0, b2.Scan0, o2.Length); row2Edges.UnlockBits(b2);
        using (Graphics g = Graphics.FromImage(row2Edges)) {
            using (var penF = new Pen(Color.FromArgb(130, 140, 255, 160), 1.5f)) {
                penF.DashStyle = DashStyle.Dash; g.DrawRectangle(penF, focusRect);
            }
        }
        rep.ClosedInkPct = 100.0 * hardN / Math.Max(1, focTot + secTot);
        rep.SoftEdgeShare = 100.0 * softN / Math.Max(1, softN + hardN);
        rep.FocusHardPct = 100.0 * focHard / Math.Max(1, focTot);
        rep.SecHardPct = 100.0 * secHard / Math.Max(1, secTot);
        rep.LostFoundRatio = rep.FocusHardPct / Math.Max(0.5, rep.SecHardPct);

        int fSz = 320;
        row3Face = new Bitmap(fSz, fSz, PixelFormat.Format24bppRgb);
        row3FaceGray = new Bitmap(fSz, 86, PixelFormat.Format24bppRgb);
        if (eyeRX > eyeLX) {
            double dxE = eyeRX - eyeLX, dyE = eyeRY - eyeLY;
            double fScale = 124.0 / Math.Max(1.0, Math.Sqrt(dxE*dxE + dyE*dyE));
            double angDeg = Math.Atan2(dyE, dxE) * 180.0 / Math.PI;
            using (Graphics g = Graphics.FromImage(row3Face)) {
                g.Clear(Color.FromArgb(14, 17, 26));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TranslateTransform(fSz * 0.5f, fSz * 0.44f);
                g.RotateTransform((float)(-angDeg));
                g.ScaleTransform((float)fScale, (float)fScale);
                g.TranslateTransform((float)(-(eyeLX+eyeRX)*0.5), (float)(-(eyeLY+eyeRY)*0.5));
                g.DrawImage(src, 0, 0, src.Width, src.Height);
            }
            using (Graphics gg2 = Graphics.FromImage(row3FaceGray)) {
                gg2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (var ia = new ImageAttributes()) {
                    ia.SetColorMatrix(new ColorMatrix(new float[][] {
                        new float[]{0.30f,0.30f,0.30f,0,0}, new float[]{0.59f,0.59f,0.59f,0,0},
                        new float[]{0.11f,0.11f,0.11f,0,0}, new float[]{0,0,0,1,0}, new float[]{0,0,0,0,1}
                    }));
                    gg2.DrawImage(row3Face, new Rectangle(0,0,fSz,86), 0, 58, fSz, 200, GraphicsUnit.Pixel, ia);
                }
            }
            var fb = row3Face.LockBits(new Rectangle(0,0,fSz,fSz), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            int fst = fb.Stride; byte[] fbuf = new byte[Math.Abs(fst)*fSz]; Marshal.Copy(fb.Scan0, fbuf, 0, fbuf.Length); row3Face.UnlockBits(fb);
            double foreSum = 0, cheekSum = 0; int foreN = 0, cheekN = 0, mistN = 0, calmN = 0, cheekTot = 0;
            for (int y = 70; y < 270; y++) {
                int row = y * fst;
                for (int x = 55; x < 265; x++) {
                    int i = row + x*3;
                    double r = fbuf[i+2], g = fbuf[i+1], b = fbuf[i];
                    double yv = 0.299*r + 0.587*g + 0.114*b;
                    if (y >= 75 && y <= 122 && x >= 85 && x <= 235 && yv > 125) { foreSum += yv; foreN++; }
                    if (y >= 165 && y <= 235 && x >= 75 && x <= 245 && yv > 175 && r > g - 5) {
                        cheekSum += yv; cheekN++; cheekTot++;
                        if (r - g >= 18) mistN++;
                        if (x > 56 && x < 264) {
                            double yL = 0.299*fbuf[i-1]+0.587*fbuf[i-2]+0.114*fbuf[i-3];
                            double yR = 0.299*fbuf[i+5]+0.587*fbuf[i+4]+0.114*fbuf[i+3];
                            if (Math.Abs(yR - yL) < 10.0) calmN++;
                        }
                    }
                }
            }
            rep.ForeheadDrop = (cheekSum / Math.Max(1, cheekN)) - (foreSum / Math.Max(1, foreN));
            rep.CheekMistPct = 100.0 * mistN / Math.Max(1, cheekTot);
            rep.FaceCalmPct  = 100.0 * calmN / Math.Max(1, cheekTot);
        }
        norm.Dispose();
    }
}
"@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

$entries = @()
if ($OfficialEmaPath -and (Test-Path $OfficialEmaPath)) {
    $b = [System.Drawing.Bitmap]::FromFile($OfficialEmaPath)
    $r1=$null;$r2=$null;$r3=$null;$r3g=$null;$rp=New-Object ManosabaPerceptionAudit+Report
    [ManosabaPerceptionAudit]::Analyze($b, "Official Ema_003", 872, 474, 1046, 502, [ref]$r1, [ref]$r2, [ref]$r3, [ref]$r3g, [ref]$rp)
    $entries += ,@($b, $r1, $r2, $r3, $r3g, $rp)
}
if ($OfficialHiroPath -and (Test-Path $OfficialHiroPath)) {
    $b = [System.Drawing.Bitmap]::FromFile($OfficialHiroPath)
    $r1=$null;$r2=$null;$r3=$null;$r3g=$null;$rp=New-Object ManosabaPerceptionAudit+Report
    [ManosabaPerceptionAudit]::Analyze($b, "Official Hiro_003", 372, 444, 538, 392, [ref]$r1, [ref]$r2, [ref]$r3, [ref]$r3g, [ref]$rp)
    $entries += ,@($b, $r1, $r2, $r3, $r3g, $rp)
}
$cb = [System.Drawing.Bitmap]::FromFile($CandidatePath)
$cr1=$null;$cr2=$null;$cr3=$null;$cr3g=$null;$crp=New-Object ManosabaPerceptionAudit+Report
[ManosabaPerceptionAudit]::Analyze($cb, $CandidateName, $EyeLX, $EyeLY, $EyeRX, $EyeRY, [ref]$cr1, [ref]$cr2, [ref]$cr3, [ref]$cr3g, [ref]$crp)
$entries += ,@($cb, $cr1, $cr2, $cr3, $cr3g, $crp)

foreach ($e in $entries) {
    $st = $e[5]
    Write-Output ("{0,-20} | Shapes={1,2} Top3Rest={2,4:F1}% Dir={3,5:F1}deg(Δ90={4,4:F1}) | Hard={5,4:F1}% Focus/Sec={6:F1}%/{7:F1}% ({8:F2}x) | ForeDrop={9,4:F1} Mist={10,4:F1}%" -f `
        $st.Name, $st.ShapeCount, $st.Top3RestPct, $st.DirAngleDeg, [Math]::Abs($st.DirAngleDeg - 90.0), `
        $st.ClosedInkPct, $st.FocusHardPct, $st.SecHardPct, $st.LostFoundRatio, $st.ForeheadDrop, $st.CheekMistPct)
}

if ($OutBoardPath) {
    $n = $entries.Count; $colW = 420; $pad = 12; $W = $colW * $n + $pad * ($n + 1)
    $r1H = 445; $r2H = 445; $r3H = 435; $r4H = 185; $hdr = 34; $capH = 38
    $H = $pad + ($hdr+$r1H+$capH+$pad) + ($hdr+$r2H+$capH+$pad) + ($hdr+$r3H+$capH+$pad) + ($hdr+$r4H+$pad)
    $board = New-Object System.Drawing.Bitmap($W, $H, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($board); $g.Clear([System.Drawing.Color]::FromArgb(12,15,24)); $g.InterpolationMode = 'HighQualityBicubic'
    $fSec = New-Object System.Drawing.Font("Microsoft YaHei UI", 11.5, [System.Drawing.FontStyle]::Bold)
    $fCol = New-Object System.Drawing.Font("Microsoft YaHei UI", 10, [System.Drawing.FontStyle]::Bold)
    $fMet = New-Object System.Drawing.Font("Consolas", 9.0, [System.Drawing.FontStyle]::Bold)
    $brCard = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(18,22,34))
    function Fit-Img($g, $img, $box) {
        $sc = [Math]::Min(($box.Width-10)/[double]$img.Width, ($box.Height-10)/[double]$img.Height)
        $dw = [int]($img.Width*$sc); $dh = [int]($img.Height*$sc)
        $g.DrawImage($img, ($box.X+[int](($box.Width-$dw)/2)), ($box.Y+[int](($box.Height-$dh)/2)), $dw, $dh)
    }
    $y = $pad
    $g.DrawString("ROW 1 · Squint Notan (r=10px) + 4-Tier Shapes + Diagonal Key->Shadow Vector", $fSec, [System.Drawing.Brushes]::Gold, $pad, $y); $y += $hdr
    for ($i = 0; $i -lt $n; $i++) {
        $ox = $pad + $i*($colW+$pad); $st = $entries[$i][5]
        $g.FillRectangle($brCard, $ox, $y, $colW, ($r1H+$capH))
        $g.DrawString($st.Name, $fCol, [System.Drawing.Brushes]::Gold, ($ox+8), ($y+4))
        Fit-Img $g $entries[$i][1] (New-Object System.Drawing.Rectangle($ox, ($y+24), $colW, ($r1H-26)))
        $g.DrawString(("Shapes={0} Top3Rest={1:F0}% Dir={2:F1}deg" -f $st.ShapeCount, $st.Top3RestPct, $st.DirAngleDeg), $fMet, [System.Drawing.Brushes]::White, ($ox+8), ($y+$r1H+10))
    }
    $y += $r1H + $capH + $pad
    $g.DrawString("ROW 2 · Lost-and-Found Edge Heatmap (Gold=Hard Ink | Cyan=Soft Edge | Black=Rest)", $fSec, [System.Drawing.Brushes]::Cyan, $pad, $y); $y += $hdr
    for ($i = 0; $i -lt $n; $i++) {
        $ox = $pad + $i*($colW+$pad); $st = $entries[$i][5]
        $g.FillRectangle($brCard, $ox, $y, $colW, ($r2H+$capH))
        Fit-Img $g $entries[$i][2] (New-Object System.Drawing.Rectangle($ox, ($y+4), $colW, ($r2H-8)))
        $g.DrawString(("Hard={0:F1}% Focus/Sec={1:F1}%/{2:F1}% ({3:F2}x)" -f $st.ClosedInkPct, $st.FocusHardPct, $st.SecHardPct, $st.LostFoundRatio), $fMet, [System.Drawing.Brushes]::LightGreen, ($ox+8), ($y+$r2H+10))
    }
    $y += $r2H + $capH + $pad
    $g.DrawString("ROW 3 · IPD-Aligned Pure Face Strip + Greyscale Brow Shadow", $fSec, [System.Drawing.Brushes]::LightPink, $pad, $y); $y += $hdr
    for ($i = 0; $i -lt $n; $i++) {
        $ox = $pad + $i*($colW+$pad); $st = $entries[$i][5]
        $g.FillRectangle($brCard, $ox, $y, $colW, ($r3H+$capH))
        $fx = $ox + [int](($colW - 320)/2)
        $g.DrawImage($entries[$i][3], $fx, ($y+8), 320, 320); $g.DrawImage($entries[$i][4], $fx, ($y+336), 320, 86)
        $g.DrawString(("ForeDrop={0:F1} Mist={1:F0}% Calm={2:F0}%" -f $st.ForeheadDrop, $st.CheekMistPct, $st.FaceCalmPct), $fMet, [System.Drawing.Brushes]::White, ($ox+8), ($y+$r3H+10))
    }
    $y += $r3H + $capH + $pad
    $g.DrawString("ROW 4 · 140px First-Glance Strip", $fSec, [System.Drawing.Brushes]::LightGray, $pad, $y); $y += $hdr
    $g.FillRectangle($brCard, $pad, $y, ($W-$pad*2), $r4H)
    $tH = 152; $gapT = 80; $startX = [int](($W - (152*$n + $gapT*($n-1))) / 2)
    for ($i = 0; $i -lt $n; $i++) {
        $b = $entries[$i][0]; $sc = $tH / [double]$b.Height; $tw = [int]($b.Width * $sc)
        $g.DrawImage($b, ($startX + $i*(152+$gapT) + [int]((152-$tw)/2)), ($y+16), $tw, $tH)
    }
    $dir = Split-Path $OutBoardPath -Parent; if ($dir) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $board.Save($OutBoardPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $board.Dispose(); $fSec.Dispose(); $fCol.Dispose(); $fMet.Dispose(); $brCard.Dispose()
    Write-Output "Saved perception board: $OutBoardPath"
}

foreach ($e in $entries) { $e[0].Dispose(); $e[1].Dispose(); $e[2].Dispose(); $e[3].Dispose(); $e[4].Dispose() }
