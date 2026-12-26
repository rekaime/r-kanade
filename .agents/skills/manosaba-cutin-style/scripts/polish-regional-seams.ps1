param(
    [Parameter(Mandatory = $true)]
    [string]$PortraitPath,
    [Parameter(Mandatory = $true)]
    [string]$OutPath,
    [Parameter(Mandatory = $true)]
    [ValidateSet("HannaCounter", "HannaDodge", "SherryCounter", "SherryDodge")]
    [string]$Profile,
    [switch]$RebuildLumShadow
)

$ErrorActionPreference = "Stop"
if (!(Test-Path $PortraitPath)) { throw "PortraitPath not found: $PortraitPath" }
$outDir = Split-Path $OutPath -Parent
if ($outDir -and !(Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

Add-Type -AssemblyName System.Drawing

$code = @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class ManosabaRegionalSeamPolisher
{
    private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
    private static double SmoothStep(double e0, double e1, double x)
    {
        double t = Clamp((x - e0) / (e1 - e0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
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

    private static void HsvToRgb(double h, double s, double v, out double r, out double g, out double b)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        double c = v * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = v - c;
        double rp = 0, gp = 0, bp = 0;
        if (h < 60) { rp = c; gp = x; }
        else if (h < 120) { rp = x; gp = c; }
        else if (h < 180) { gp = c; bp = x; }
        else if (h < 240) { gp = x; bp = c; }
        else if (h < 300) { rp = x; bp = c; }
        else { rp = c; bp = x; }
        r = Clamp(rp + m, 0.0, 1.0);
        g = Clamp(gp + m, 0.0, 1.0);
        b = Clamp(bp + m, 0.0, 1.0);
    }

    private static double LerpHue(double h0, double h1, double t)
    {
        double diff = ((h1 - h0 + 540.0) % 360.0) - 180.0;
        return ((h0 + diff * t) % 360.0 + 360.0) % 360.0;
    }

    private static double EllipticalMask(double x, double y, double cx, double cy, double rx, double ry, double angleRad, double feather)
    {
        double dx = x - cx, dy = y - cy;
        double ca = Math.Cos(angleRad), sa = Math.Sin(angleRad);
        double ux = (dx * ca + dy * sa) / rx;
        double uy = (-dx * sa + dy * ca) / ry;
        double d = Math.Sqrt(ux * ux + uy * uy);
        return 1.0 - SmoothStep(1.0 - feather, 1.0 + feather, d);
    }

    private static double RectFeather(double x, double y, double x0, double y0, double x1, double y1, double f)
    {
        double wx = SmoothStep(x0 - f, x0 + f, x) * (1.0 - SmoothStep(x1 - f, x1 + f, x));
        double wy = SmoothStep(y0 - f, y0 + f, y) * (1.0 - SmoothStep(y1 - f, y1 + f, y));
        return wx * wy;
    }

    private static void BoxBlurRgbMasked(double[] sr, double[] sg, double[] sb, byte[] alp, int w, int h, int rad,
                                         out double[] dr, out double[] dg, out double[] db)
    {
        double[] tr = new double[w * h], tg = new double[w * h], tb = new double[w * h];
        dr = new double[w * h]; dg = new double[w * h]; db = new double[w * h];
        for (int y = 0; y < h; y++) {
            int row = y * w;
            for (int x = 0; x < w; x++) {
                int id = row + x;
                if (alp[id] < 160) { tr[id] = sr[id]; tg[id] = sg[id]; tb[id] = sb[id]; continue; }
                double ar = 0, ag = 0, ab = 0; int c = 0;
                int k0 = Math.Max(0, x - rad), k1 = Math.Min(w - 1, x + rad);
                for (int k = k0; k <= k1; k++) {
                    if (alp[row + k] >= 160) { ar += sr[row + k]; ag += sg[row + k]; ab += sb[row + k]; c++; }
                }
                if (c > 0) { tr[id] = ar / c; tg[id] = ag / c; tb[id] = ab / c; }
            }
        }
        for (int x = 0; x < w; x++) {
            for (int y = 0; y < h; y++) {
                int id = y * w + x;
                if (alp[id] < 160) { dr[id] = tr[id]; dg[id] = tg[id]; db[id] = tb[id]; continue; }
                double ar = 0, ag = 0, ab = 0; int c = 0;
                int k0 = Math.Max(0, y - rad), k1 = Math.Min(h - 1, y + rad);
                for (int k = k0; k <= k1; k++) {
                    int kid = k * w + x;
                    if (alp[kid] >= 160) { ar += tr[kid]; ag += tg[kid]; ab += tb[kid]; c++; }
                }
                if (c > 0) { dr[id] = ar / c; dg[id] = ag / c; db[id] = ab / c; }
            }
        }
    }

    public static void Polish(string inPath, string outPath, string profile)
    {
        bool isHanna   = profile.StartsWith("Hanna");
        bool isCounter = profile.EndsWith("Counter");

        Bitmap src = (Bitmap)Bitmap.FromFile(inPath);
        int w = src.Width, h = src.Height;
        Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst)) g.DrawImage(src, 0, 0, w, h);
        src.Dispose();

        BitmapData bd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        int st = bd.Stride;
        byte[] buf = new byte[Math.Abs(st) * h];
        Marshal.Copy(bd.Scan0, buf, 0, buf.Length);

        double[] R = new double[w * h], G = new double[w * h], B = new double[w * h];
        byte[] A = new byte[w * h];
        bool[] nearEdge = new bool[w * h];

        for (int y = 0; y < h; y++) {
            int row = y * st;
            for (int x = 0; x < w; x++) {
                int i = row + x * 4, id = y * w + x;
                R[id] = buf[i + 2] / 255.0;
                G[id] = buf[i + 1] / 255.0;
                B[id] = buf[i + 0] / 255.0;
                A[id] = buf[i + 3];
            }
        }
        // Protect outer 2px silhouette edge so alpha contour remains razor clean
        for (int y = 2; y < h - 2; y++) {
            for (int x = 2; x < w - 2; x++) {
                int id = y * w + x;
                if (A[id] < 200) { nearEdge[id] = true; continue; }
                if (A[id - 2] < 180 || A[id + 2] < 180 || A[id - 2 * w] < 180 || A[id + 2 * w] < 180)
                    nearEdge[id] = true;
            }
        }

        // Dual Protection Masks (v11.1+ Architecture):
        //   eyeTightProt -> ONLY irises + serrated dark charcoal upper lash bars (allows bang tips right above lashes to bleed!)
        //   landmarkProt -> adds brows, shouting/smirk mouth, gems, pigeon, magnifying glass, focal accessories
        double[] eyeTightProt = new double[w * h];
        double[] landmarkProt = new double[w * h];

        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                double ep = 0.0, lp = 0.0;
                if (isHanna) {
                    if (isCounter) {
                        // Hanna_003_Counter (768x917) exact grid-calibrated landmarks
                        ep = Math.Max(ep, EllipticalMask(x, y, 130, 197, 30, 18, -0.18, 0.16));
                        ep = Math.Max(ep, EllipticalMask(x, y, 207, 181, 31, 18, -0.18, 0.16));
                        lp = ep;
                        lp = Math.Max(lp, EllipticalMask(x, y, 132, 172, 24, 8, -0.05, 0.20) * 0.65);
                        lp = Math.Max(lp, EllipticalMask(x, y, 205, 158, 24, 8, -0.30, 0.20) * 0.65);
                        lp = Math.Max(lp, EllipticalMask(x, y, 179, 232, 24, 18, -0.10, 0.20));       // Fierce scolding coral mouth
                        lp = Math.Max(lp, EllipticalMask(x, y, 185, 278, 18, 14, 0.0, 0.22));         // White-flower choker
                        lp = Math.Max(lp, EllipticalMask(x, y, 492, 530, 50, 44, 0.0, 0.25) * 0.80);  // Golden hip rose
                    } else {
                        // Hanna_002_Dodge (768x917) exact grid-calibrated landmarks
                        ep = Math.Max(ep, EllipticalMask(x, y, 132, 206, 30, 17, -0.18, 0.16));
                        ep = Math.Max(ep, EllipticalMask(x, y, 208, 189, 31, 17, -0.18, 0.16));
                        lp = ep;
                        lp = Math.Max(lp, EllipticalMask(x, y, 130, 178, 24, 8, -0.18, 0.20) * 0.65);
                        lp = Math.Max(lp, EllipticalMask(x, y, 204, 162, 24, 8, -0.18, 0.20) * 0.65);
                        lp = Math.Max(lp, EllipticalMask(x, y, 492, 530, 50, 44, 0.0, 0.25) * 0.80);  // Golden hip rose
                    }
                } else {
                    if (isCounter) {
                        // Sherry_003_Counter (886x887) exact grid-calibrated landmarks
                        ep = Math.Max(ep, EllipticalMask(x, y, 546, 158, 30, 19, 0.44, 0.15));        // Wide-open left E1 eye
                        ep = Math.Max(ep, EllipticalMask(x, y, 613, 190, 30, 19, 0.44, 0.15));        // Wide-open right E1 eye
                        lp = ep;
                        lp = Math.Max(lp, EllipticalMask(x, y, 570, 212, 28, 22, 0.40, 0.20));        // Wide fanged bright shout mouth
                        lp = Math.Max(lp, EllipticalMask(x, y, 505,  32, 46, 36, 0.0, 0.22));         // White pigeon doll
                        lp = Math.Max(lp, EllipticalMask(x, y, 540, 290, 15, 15, 0.0, 0.22));         // Neck bronze gem
                        lp = Math.Max(lp, EllipticalMask(x, y, 512, 384, 22, 28, 0.0, 0.22));         // Vest bronze bows
                        lp = Math.Max(lp, EllipticalMask(x, y, 488, 286, 16, 16, 0.0, 0.22));         // Left wing pin
                        lp = Math.Max(lp, EllipticalMask(x, y, 598, 306, 16, 16, 0.0, 0.22));         // Right wing pin
                        lp = Math.Max(lp, EllipticalMask(x, y, 668, 522, 38, 34, 0.0, 0.22) * 0.85);  // Satchel emblem
                    } else {
                        // Sherry_002_Dodge (886x887) exact grid-calibrated landmarks
                        ep = Math.Max(ep, EllipticalMask(x, y, 546, 161, 30, 16, 0.44, 0.15));        // Half-lidded left E1 eye
                        ep = Math.Max(ep, EllipticalMask(x, y, 613, 193, 30, 16, 0.44, 0.15));        // Half-lidded right E1 eye
                        lp = ep;
                        lp = Math.Max(lp, EllipticalMask(x, y, 574, 214, 24, 12, 0.40, 0.22));        // Cheeky smirk
                        lp = Math.Max(lp, EllipticalMask(x, y, 505,  32, 46, 36, 0.0, 0.22));         // White pigeon doll
                        lp = Math.Max(lp, EllipticalMask(x, y, 284, 285, 48, 52, -0.35, 0.20));       // Magnifying glass lens
                        lp = Math.Max(lp, EllipticalMask(x, y, 540, 290, 15, 15, 0.0, 0.22));         // Neck bronze gem
                        lp = Math.Max(lp, EllipticalMask(x, y, 512, 384, 22, 28, 0.0, 0.22));         // Vest bronze bows
                        lp = Math.Max(lp, EllipticalMask(x, y, 488, 286, 16, 16, 0.0, 0.22));         // Left wing pin
                        lp = Math.Max(lp, EllipticalMask(x, y, 598, 306, 16, 16, 0.0, 0.22));         // Right wing pin
                        lp = Math.Max(lp, EllipticalMask(x, y, 668, 522, 38, 34, 0.0, 0.22) * 0.85);  // Satchel emblem
                    }
                }
                eyeTightProt[id] = ep;
                landmarkProt[id] = lp;
            }
        }

        // =========================================================================
        // PASS 1: Edge-Preserving Bilateral Polish Strictly on Flat Interiors
        // =========================================================================
        {
            double[] nR = (double[])R.Clone(), nG = (double[])G.Clone(), nB = (double[])B.Clone();
            double inv2SigS2 = 1.0 / (2.0 * 1.50 * 1.50);
            double inv2SigR2 = 1.0 / (2.0 * 0.066 * 0.066);
            double bStr = isHanna ? 0.72 : 0.68;
            for (int y = 2; y < h - 2; y++) {
                for (int x = 2; x < w - 2; x++) {
                    int id = y * w + x;
                    if (A[id] < 200 || nearEdge[id]) continue;
                    double wProt = 1.0 - landmarkProt[id];
                    if (wProt < 0.05) continue;
                    double cr = R[id], cg = G[id], cb = B[id];
                    double sr = 0, sg = 0, sb = 0, wSum = 0;
                    for (int dy = -2; dy <= 2; dy++) {
                        int yOff = (y + dy) * w;
                        for (int dx = -2; dx <= 2; dx++) {
                            int nid = yOff + x + dx;
                            if (A[nid] < 200) continue;
                            double dr = R[nid] - cr, dg = G[nid] - cg, db = B[nid] - cb;
                            double d2 = dr * dr + dg * dg + db * db;
                            double wt = Math.Exp(-(dx * dx + dy * dy) * inv2SigS2 - d2 * inv2SigR2);
                            sr += R[nid] * wt; sg += G[nid] * wt; sb += B[nid] * wt; wSum += wt;
                        }
                    }
                    if (wSum > 1e-6) {
                        double blend = bStr * wProt;
                        nR[id] = cr + (sr / wSum - cr) * blend;
                        nG[id] = cg + (sg / wSum - cg) * blend;
                        nB[id] = cb + (sb / wSum - cb) * blend;
                    }
                }
            }
            R = nR; G = nG; B = nB;
        }

        double[] b2R, b2G, b2B, b5R, b5G, b5B;
        BoxBlurRgbMasked(R, G, B, A, w, h, 2, out b2R, out b2G, out b2B);
        BoxBlurRgbMasked(R, G, B, A, w, h, 5, out b5R, out b5G, out b5B);
        double[] lum = new double[w * h];
        for (int i = 0; i < w * h; i++) lum[i] = 0.299 * R[i] + 0.587 * G[i] + 0.114 * B[i];

        // =========================================================================
        // PASS 2: Surface-Gated Colored Linework + Enhanced Hair/Hand/White-Cloth
        //         Ink Softening + Below-Waist Dissolution (Preserves PitchBlk ~20%-30%!)
        // =========================================================================
        double[] p2R = (double[])R.Clone(), p2G = (double[])G.Clone(), p2B = (double[])B.Clone();
        double waistStart = isHanna ? 550.0 : 420.0;
        double waistEnd   = isHanna ? 625.0 : 495.0;

        for (int y = 3; y < h - 3; y++) {
            double lowerT = SmoothStep(waistStart, waistEnd, y);
            for (int x = 3; x < w - 3; x++) {
                int id = y * w + x;
                if (A[id] < 200 || nearEdge[id]) continue;
                double wProt = 1.0 - landmarkProt[id];
                if (wProt < 0.05) continue;

                double maxNb = lum[id];
                for (int dy = -2; dy <= 2; dy++) {
                    for (int dx = -2; dx <= 2; dx++) {
                        int nid = (y + dy) * w + (x + dx);
                        if (A[nid] >= 200 && lum[nid] > maxNb) maxNb = lum[nid];
                    }
                }
                double dip = maxNb - lum[id];
                if (lum[id] >= 0.48 || dip < 0.11) continue;

                double inkMask = SmoothStep(0.11, 0.24, dip) * (1.0 - SmoothStep(0.37, 0.48, lum[id])) * wProt;
                if (inkMask < 0.02) continue;

                double cr = R[id], cg = G[id], cb = B[id];
                double hh, ss, vv; RgbToHsv(cr, cg, cb, out hh, out ss, out vv);

                // Surface-luminance gate: keeps dark-on-dark gothic cloth crevices deep (V~0.11-0.16)
                // while lifting bright-surface interior lines (hair/skin/hands/white-cloth) to crisp studio colored ink!
                double brightSurfaceGate = SmoothStep(0.32, 0.54, maxNb);

                bool inHand = false, inWhiteCloth = false, inHair = false, inHatSeam = false;
                double tgtH, tgtS, minV;
                if (isHanna) {
                    if (isCounter) {
                        inHand = (RectFeather(x, y, 118, 492, 188, 568, 14) > 0.25) ||
                                 (RectFeather(x, y, 322, 292, 408, 388, 14) > 0.25);
                    } else {
                        inHand = (RectFeather(x, y, 160, 310, 232, 415, 14) > 0.25) ||
                                 (RectFeather(x, y, 180, 465, 292, 542, 14) > 0.25);
                    }
                    bool inFan = isCounter
                        ? (RectFeather(x, y, 340, 275, 530, 475, 16) > 0.25)
                        : (RectFeather(x, y, 70, 210, 285, 355, 14) > 0.25);
                    inWhiteCloth = (y >= 365 && y <= 630 && x >= 45 && x <= 385 && maxNb > 0.50);
                    inHair = ((y < 245 && x > 55 && x < 285) || (x > 265 && y < 530));
                    inHatSeam = (y >= 88 && y <= 136 && x >= 75 && x <= 265);

                    if (inHand) { tgtH = 14.0; tgtS = 0.48; minV = 0.30; }
                    else if (inFan) { tgtH = 34.0; tgtS = 0.44; minV = 0.31; }
                    else if (inHair) { tgtH = 54.0; tgtS = 0.54; minV = 0.30; }
                    else if (inWhiteCloth) { tgtH = 95.0; tgtS = 0.42; minV = 0.27; }
                    else if (lowerT < 0.5) { tgtH = 110.0; tgtS = 0.58; minV = 0.15; }
                    else { tgtH = 136.0; tgtS = 0.72; minV = 0.16; }
                } else {
                    if (isCounter) {
                        inHand = (RectFeather(x, y, 182, 158, 382, 408, 16) > 0.25) ||
                                 (RectFeather(x, y, 718, 378, 808, 448, 14) > 0.25);
                        inWhiteCloth = ((RectFeather(x, y, 345, 240, 485, 400, 14) > 0.25) ||
                                        (RectFeather(x, y, 615, 320, 745, 455, 14) > 0.25) ||
                                        (RectFeather(x, y, 468, 225, 615, 345, 14) > 0.25)) && maxNb > 0.56;
                    } else {
                        inHand = (RectFeather(x, y, 290, 315, 372, 410, 14) > 0.25) ||
                                 (RectFeather(x, y, 655, 70, 742, 168, 14) > 0.25);
                        inWhiteCloth = ((RectFeather(x, y, 335, 310, 475, 455, 14) > 0.25) ||
                                        (RectFeather(x, y, 665, 130, 800, 345, 14) > 0.25) ||
                                        (RectFeather(x, y, 470, 225, 620, 345, 14) > 0.25)) && maxNb > 0.56;
                    }
                    inHair = (y < 248 && x > 415 && x < 685);
                    inHatSeam = (y >= 55 && y <= 115 && x >= 475 && x <= 660);
                    bool inLeg = (y > 580 && x > 435 && x < 620);

                    if (inHand) { tgtH = 318.0; tgtS = 0.42; minV = 0.31; }       // Refined Ema plum-mauve finger ink!
                    else if (inLeg) { tgtH = 248.0; tgtS = 0.52; minV = 0.22; }
                    else if (inHair) { tgtH = 220.0; tgtS = 0.62; minV = 0.31; }  // Royal cobalt hair-cloud ink!
                    else if (inWhiteCloth) { tgtH = 222.0; tgtS = 0.48; minV = 0.29; }
                    else if (lowerT < 0.5) { tgtH = 226.0; tgtS = 0.68; minV = 0.15; }
                    else { tgtH = 228.0; tgtS = 0.76; minV = 0.16; }
                }

                // 1) Surface-gated colored-ink lift
                double liftAmt = (0.34 + 0.66 * brightSurfaceGate) * 0.78 * inkMask;
                double effMinV = 0.11 + (minV - 0.11) * brightSurfaceGate;
                double newV = Math.Max(vv, vv + (effMinV - vv) * liftAmt);
                double newH = LerpHue(hh, tgtH, (0.55 + 0.35 * (1.0 - ss)) * liftAmt);
                double newS = Clamp(ss + (tgtS - ss) * 0.68 * liftAmt, 0.0, 0.86);
                double lr, lg, lb; HsvToRgb(newH, newS, newV, out lr, out lg, out lb);

                // 2) Route A Upper-Body Perceptibility Polish: Hand Thinning, White-Cloth Fold Calm, Hair-Cloud Softening
                if (inHand && maxNb > 0.58) {
                    double thin = 0.40 * inkMask;
                    lr = lr + (b2R[id] * 0.87 - lr) * thin;
                    lg = lg + (b2G[id] * 0.84 - lg) * thin;
                    lb = lb + (b2B[id] * 0.86 - lb) * thin;
                } else if (inWhiteCloth) {
                    double wDissolve = (isHanna ? 0.46 : 0.40) * inkMask;
                    lr = lr + (b2R[id] * 0.85 - lr) * wDissolve;
                    lg = lg + (b2G[id] * 0.86 - lg) * wDissolve;
                    lb = lb + (b2B[id] * (isHanna ? 0.85 : 0.90) - lb) * wDissolve;
                } else if (inHair && maxNb > 0.50) {
                    double hSoft = (inHatSeam ? 0.42 : 0.36) * inkMask;
                    lr = lr + (b2R[id] * 0.85 - lr) * hSoft;
                    lg = lg + (b2G[id] * 0.85 - lg) * hSoft;
                    lb = lb + (b2B[id] * 0.86 - lb) * hSoft;
                }

                // 3) Below-Waist Lineart Dissolution (Law 1: Skirt pleats, petticoat ruffles, bottom roses)
                if (lowerT > 0.01) {
                    double dis = (isHanna ? 0.62 : 0.64) * lowerT * inkMask;
                    double sr = b2R[id] * 0.83, sg = b2G[id] * 0.83, sb = b2B[id] * 0.83;
                    double sh, ss2, sv; RgbToHsv(sr, sg, sb, out sh, out ss2, out sv);
                    HsvToRgb(LerpHue(sh, tgtH, 0.32), Math.Max(ss2, Math.Min(0.78, ss2 + 0.14)), sv, out sr, out sg, out sb);
                    lr = lr + (sr - lr) * dis;
                    lg = lg + (sg - lg) * dis;
                    lb = lb + (sb - lb) * dis;
                }

                p2R[id] = Clamp(lr, 0.0, 1.0);
                p2G[id] = Clamp(lg, 0.0, 1.0);
                p2B[id] = Clamp(lb, 0.0, 1.0);
            }
        }
        R = p2R; G = p2G; B = p2B;

        // =========================================================================
        // PASS 3: Translucent Skin-Bleed Bang Tips (Strictly Uses eyeTightProt!)
        // =========================================================================
        {
            double[] p3R = (double[])R.Clone(), p3G = (double[])G.Clone(), p3B = (double[])B.Clone();
            int bx0 = isHanna ? 94 : 512, bx1 = isHanna ? 244 : 655;
            int by0 = isHanna ? 112 : 84, by1 = isHanna ? 196 : 196;
            int maxDist = 23;

            for (int y = by0; y <= by1; y++) {
                for (int x = bx0; x <= bx1; x++) {
                    int id = y * w + x;
                    if (A[id] < 200) continue;
                    double wEyeFree = 1.0 - eyeTightProt[id];
                    if (wEyeFree < 0.15) continue;

                    double cr = R[id], cg = G[id], cb = B[id];
                    double hh, ss, vv; RgbToHsv(cr, cg, cb, out hh, out ss, out vv);

                    bool isHairOrBangInk;
                    if (isHanna) {
                        bool isPinkishSkin = (vv > 0.78 && ss < 0.22 && (hh <= 28 || hh >= 325));
                        isHairOrBangInk = !isPinkishSkin;
                    } else {
                        isHairOrBangInk = (cb > cr + 0.012) || (vv < 0.66 && !(hh <= 22 && ss > 0.28));
                    }
                    if (!isHairOrBangInk) continue;

                    int bestD = maxDist + 1;
                    double skR = 0.94, skG = 0.85, skB = 0.84;
                    for (int d = 1; d <= maxDist; d++) {
                        int sx = isHanna ? (int)Math.Round(x + d * 0.15) : (int)Math.Round(x - d * 0.42);
                        int sy = y + d;
                        if (sx < 0 || sx >= w || sy < 0 || sy >= h) break;
                        int sid = sy * w + sx;
                        if (A[sid] < 200 || eyeTightProt[sid] > 0.5) continue;
                        double sr = R[sid], sg = G[sid], sb = B[sid];
                        double sh, sss, sv; RgbToHsv(sr, sg, sb, out sh, out sss, out sv);
                        bool hitSkin = (sv > 0.76 && sss < 0.25 && (sr - sb) > 0.015 && (sh <= 30 || sh >= 320));
                        if (hitSkin) { bestD = d; skR = sr; skG = sg; skB = sb; break; }
                    }
                    if (bestD <= maxDist) {
                        double t = Math.Pow(1.0 - (bestD - 1.0) / maxDist, 1.20);
                        double tipBlend = (isHanna ? 0.62 : 0.60) * t * wEyeFree;
                        double targetR = Math.Min(0.95, skR * 0.99);
                        double targetG = Math.Min(0.91, skG * 0.96);
                        double targetB = Math.Min(0.91, skB * 0.97);
                        p3R[id] = Clamp(cr + (targetR - cr) * tipBlend, 0.0, 1.0);
                        p3G[id] = Clamp(cg + (targetG - cg) * tipBlend, 0.0, 1.0);
                        p3B[id] = Clamp(cb + (targetB - cb) * tipBlend, 0.0, 1.0);
                    }
                }
            }
            R = p3R; G = p3G; B = p3B;
        }

        // =========================================================================
        // PASS 4: Shared Hand-to-Cuff Twilight Hue Bridge
        // =========================================================================
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                if (A[id] < 200 || landmarkProt[id] > 0.6) continue;
                double hm = 0.0;
                if (isHanna) {
                    hm = isCounter
                        ? Math.Max(RectFeather(x, y, 118, 492, 188, 568, 16), RectFeather(x, y, 322, 292, 408, 388, 16))
                        : Math.Max(RectFeather(x, y, 162, 312, 226, 415, 16), RectFeather(x, y, 182, 468, 288, 538, 16));
                } else {
                    hm = isCounter
                        ? Math.Max(RectFeather(x, y, 182, 158, 382, 408, 18), RectFeather(x, y, 718, 378, 808, 448, 16))
                        : Math.Max(RectFeather(x, y, 290, 315, 372, 410, 16), RectFeather(x, y, 655, 70, 742, 168, 16));
                }
                if (hm < 0.05) continue;
                double cr = R[id], cg = G[id], cb = B[id];
                double hh, ss, vv; RgbToHsv(cr, cg, cb, out hh, out ss, out vv);
                if (vv >= 0.36 && vv <= 0.90 && ss >= 0.07 && ss <= 0.48 && (hh <= 38 || hh >= 310)) {
                    double shW = SmoothStep(0.92, 0.64, vv) * hm;
                    if (isHanna) {
                        double tr = cr * 0.93 + 0.02, tg = cg * 0.96 + 0.02, tb = cb * 0.96 + 0.02;
                        R[id] = Clamp(cr + (tr - cr) * (0.42 * shW), 0.0, 1.0);
                        G[id] = Clamp(cg + (tg - cg) * (0.42 * shW), 0.0, 1.0);
                        B[id] = Clamp(cb + (tb - cb) * (0.42 * shW), 0.0, 1.0);
                    } else {
                        // Cool twilight lavender-periwinkle shadow bridge matching icy-cerulean cuff!
                        double tr = cr * 0.83, tg = cg * 0.90, tb = Math.Min(1.0, cb * 1.12 + 0.058);
                        R[id] = Clamp(cr + (tr - cr) * (0.68 * shW), 0.0, 1.0);
                        G[id] = Clamp(cg + (tg - cg) * (0.68 * shW), 0.0, 1.0);
                        B[id] = Clamp(cb + (tb - cb) * (0.68 * shW), 0.0, 1.0);
                    }
                }
            }
        }

        // Refresh 11x11 surround before Pass 5 veil & contrast consolidation
        BoxBlurRgbMasked(R, G, B, A, w, h, 5, out b5R, out b5G, out b5B);

        // =========================================================================
        // PASS 5: Global Continuous Vertical Veil + Skirt Consolidation + Hem Bounce
        // =========================================================================
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                if (A[id] < 120) continue;
                double wProt = 1.0 - landmarkProt[id];
                double cr = R[id], cg = G[id], cb = B[id];
                double hh, ss, vv; RgbToHsv(cr, cg, cb, out hh, out ss, out vv);

                if (isHanna) {
                    double fanProt, handProt;
                    if (isCounter) {
                        // Extended lotus fan (x=345..525, y=280..470) stays luminous focal prop, lightly touched only on far lower petals
                        fanProt  = EllipticalMask(x, y, 435, 375, 96, 95, -0.30, 0.25) * 0.88;
                        handProt = Math.Max(EllipticalMask(x, y, 365, 340, 42, 46, 0.0, 0.28) * 0.82,
                                            EllipticalMask(x, y, 152, 530, 36, 38, 0.0, 0.28) * 0.68);
                    } else {
                        fanProt  = EllipticalMask(x, y, 178, 286, 114, 74, 0.0, 0.25);
                        handProt = Math.Max(EllipticalMask(x, y, 195, 362, 30, 44, 0.0, 0.28) * 0.76,
                                            EllipticalMask(x, y, 232, 502, 54, 28, 0.0, 0.28) * 0.68);
                    }
                    double roseProt = EllipticalMask(x, y, 492, 530, 52, 46, 0.0, 0.28) * 0.80;
                    double veilAllow = Math.Max(0.0, 1.0 - Math.Max(fanProt, Math.Max(handProt, roseProt)));

                    double vRamp = SmoothStep(355.0, 545.0, y) * veilAllow;
                    if (vRamp > 0.005) {
                        double isWhiteLace = SmoothStep(0.32, 0.58, vv) * (1.0 - SmoothStep(0.24, 0.45, ss));
                        double isTwinTail  = (x > 345 && y < 560 && hh >= 18 && hh <= 58) ? 1.0 : 0.0;
                        double mStr = vRamp * (0.45 + 0.55 * isWhiteLace - 0.12 * isTwinTail);

                        if (isWhiteLace > 0.1 && y >= 375 && y <= 635) {
                            double flatBlend = 0.35 * isWhiteLace * vRamp;
                            cr = cr + (b5R[id] - cr) * flatBlend;
                            cg = cg + (b5G[id] - cg) * flatBlend;
                            cb = cb + (b5B[id] - cb) * flatBlend;
                        }
                        // Near-neutral twilight sage multiply (DeltaG <= +0.03) + S<=0.15 anti-cabbage guard!
                        double mulR = 1.0 - 0.39 * mStr;
                        double mulG = 1.0 - 0.36 * mStr;
                        double mulB = 1.0 - 0.39 * mStr;
                        cr *= mulR; cg *= mulG; cb *= mulB;

                        if (isWhiteLace > 0.25 && y >= 375 && y <= 625) {
                            double lh, ls, lv; RgbToHsv(cr, cg, cb, out lh, out ls, out lv);
                            if (ls > 0.15 && lh >= 90 && lh <= 175) {
                                double targetS = 0.13 + (ls - 0.13) * 0.45;
                                HsvToRgb(lh, targetS, lv, out cr, out cg, out cb);
                            }
                        }
                    }

                    // Bottom skirt rich emerald velvet chroma + subtle emerald-jade & warm champagne hem bounce
                    double botT = SmoothStep(645.0, 865.0, y);
                    if (botT > 0.005) {
                        double bh, bs, bv; RgbToHsv(cr, cg, cb, out bh, out bs, out bv);
                        double satTarget = Math.Max(bs, Math.Min(0.86, bs + 0.16 * botT));
                        double hueTarget = LerpHue(bh, 134.0, 0.30 * botT);
                        double ridgeW = SmoothStep(0.06, 0.24, bv) * (1.0 - SmoothStep(0.42, 0.65, bv));
                        double liftV = bv + 0.056 * botT * (0.42 + 0.58 * ridgeW);
                        double rightWarm = SmoothStep(350.0, 580.0, x) * SmoothStep(0.16, 0.34, bv) * botT;
                        HsvToRgb(LerpHue(hueTarget, 82.0, 0.28 * rightWarm), satTarget, Clamp(liftV, 0.0, 1.0), out cr, out cg, out cb);
                    }
                } else {
                    // SHERRY (Counter & Dodge share identical lower-body geometry!)
                    double skirtMask = RectFeather(x, y, 315, 422, 675, 588, 22) * wProt;
                    double upperSkirtT = SmoothStep(412.0, 462.0, y) * (1.0 - 0.50 * SmoothStep(520.0, 608.0, y));
                    double sVeil = skirtMask * upperSkirtT * 0.90;
                    if (sVeil > 0.005) {
                        double gridW = SmoothStep(0.20, 0.52, vv);
                        double calm = 0.34 * sVeil * (0.45 + 0.55 * gridW);
                        cr = cr + (b5R[id] - cr) * calm;
                        cg = cg + (b5G[id] - cg) * calm;
                        cb = cb + (b5B[id] - cb) * calm;

                        cr *= (1.0 - 0.38 * sVeil);
                        cg *= (1.0 - 0.27 * sVeil);
                        cb *= (1.0 - 0.11 * sVeil);
                    }
                    double hemMask = RectFeather(x, y, 310, 520, 680, 628, 24) * wProt;
                    if (hemMask > 0.005) {
                        double bh, bs, bv; RgbToHsv(cr, cg, cb, out bh, out bs, out bv);
                        double hb = hemMask * 0.88;
                        double satT = Math.Max(bs, Math.Min(0.85, bs + 0.11 * hb));
                        double lumBoost = SmoothStep(0.14, 0.38, bv) * 0.062 * hb;
                        HsvToRgb(LerpHue(bh, 214.0, 0.28 * hb), satT, Clamp(bv + lumBoost, 0.0, 1.0), out cr, out cg, out cb);
                    }
                    double kneeMask = EllipticalMask(x, y, 488, 705, 34, 72, 0.18, 0.45);
                    if (kneeMask > 0.05) {
                        double bh, bs, bv; RgbToHsv(cr, cg, cb, out bh, out bs, out bv);
                        if (bv > 0.24 && bv < 0.65 && cb > cr) {
                            double kw = kneeMask * SmoothStep(0.24, 0.42, bv) * 0.20;
                            cr = Clamp(cr + 0.11 * kw, 0.0, 1.0);
                            cg = Clamp(cg + 0.02 * kw, 0.0, 1.0);
                            cb = Clamp(cb - 0.02 * kw, 0.0, 1.0);
                        }
                    }
                }

                R[id] = Clamp(cr, 0.0, 1.0);
                G[id] = Clamp(cg, 0.0, 1.0);
                B[id] = Clamp(cb, 0.0, 1.0);
            }
        }

        // Write back RGB with 100% STRICT 1:1 UNMODIFIED INPUT ALPHA!
        for (int y = 0; y < h; y++) {
            int row = y * st;
            for (int x = 0; x < w; x++) {
                int i = row + x * 4, id = y * w + x;
                buf[i + 2] = (byte)Math.Round(Clamp(R[id], 0.0, 1.0) * 255.0);
                buf[i + 1] = (byte)Math.Round(Clamp(G[id], 0.0, 1.0) * 255.0);
                buf[i + 0] = (byte)Math.Round(Clamp(B[id], 0.0, 1.0) * 255.0);
                buf[i + 3] = A[id];
            }
        }
        Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
        dst.UnlockBits(bd);
        dst.Save(outPath, ImageFormat.Png);
        dst.Dispose();
    }
}
"@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

[ManosabaRegionalSeamPolisher]::Polish($PortraitPath, $OutPath, $Profile)
Write-Host ("[OK] Regional Seam Polish ({0}): {1} -> {2}" -f $Profile, (Split-Path $PortraitPath -Leaf), $OutPath)

if ($RebuildLumShadow) {
    $lumScript = Join-Path $PSScriptRoot "build-lum-shadow.ps1"
    if (!(Test-Path $lumScript)) { throw "build-lum-shadow.ps1 not found at $lumScript" }
    & $lumScript -PortraitPath $OutPath
}
