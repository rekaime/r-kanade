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

public static class ManosabaDiagonalSculptor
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
                for (int k = Math.Max(0, x - rad); k <= Math.Min(w - 1, x + rad); k++)
                    if (alp[row + k] >= 160) { ar += sr[row + k]; ag += sg[row + k]; ab += sb[row + k]; c++; }
                if (c > 0) { tr[id] = ar / c; tg[id] = ag / c; tb[id] = ab / c; }
            }
        }
        for (int x = 0; x < w; x++) {
            for (int y = 0; y < h; y++) {
                int id = y * w + x;
                if (alp[id] < 160) { dr[id] = tr[id]; dg[id] = tg[id]; db[id] = tb[id]; continue; }
                double ar = 0, ag = 0, ab = 0; int c = 0;
                for (int k = Math.Max(0, y - rad); k <= Math.Min(h - 1, y + rad); k++) {
                    int kid = k * w + x;
                    if (alp[kid] >= 160) { ar += tr[kid]; ag += tg[kid]; ab += tb[kid]; c++; }
                }
                if (c > 0) { dr[id] = ar / c; dg[id] = ag / c; db[id] = ab / c; }
            }
        }
    }

    public static void Sculpt(string inPath, string outPath, string profile)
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

        double[] b4R, b4G, b4B;
        BoxBlurRgbMasked(R, G, B, A, w, h, 4, out b4R, out b4G, out b4B);

        // Directional outer-edge distance toward light source (Hanna=Upper-Left, Sherry=Upper-Right)
        double[] litRimDist = new double[w * h];
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                if (A[id] < 160) { litRimDist[id] = 999; continue; }
                double sdx = isHanna ? -1.0 : 1.0, sdy = -0.45;
                int hitD = 24;
                for (int d = 1; d <= 20; d++) {
                    int sx = (int)Math.Round(x + sdx * d), sy = (int)Math.Round(y + sdy * d);
                    if (sx < 0 || sx >= w || sy < 0 || sy >= h || A[sy * w + sx] < 120) { hitD = d; break; }
                }
                litRimDist[id] = hitD;
            }
        }

        double[] eyeProt = new double[w * h];
        double[] faceProt = new double[w * h];
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                if (isHanna) {
                    if (isCounter) {
                        double ep = 0.0;
                        ep = Math.Max(ep, EllipticalMask(x, y, 130, 197, 30, 18, -0.18, 0.16));
                        ep = Math.Max(ep, EllipticalMask(x, y, 207, 181, 31, 18, -0.18, 0.16));
                        ep = Math.Max(ep, EllipticalMask(x, y, 179, 232, 24, 18, -0.10, 0.22));
                        eyeProt[id] = ep;
                        faceProt[id] = EllipticalMask(x, y, 170, 196, 98, 92, -0.18, 0.35);
                    } else {
                        double ep = 0.0;
                        ep = Math.Max(ep, EllipticalMask(x, y, 132, 206, 30, 17, -0.18, 0.16));
                        ep = Math.Max(ep, EllipticalMask(x, y, 208, 189, 31, 17, -0.18, 0.16));
                        eyeProt[id] = ep;
                        // Protect face + chin-level white lotus fan (y=215..355) & holding hand cleanly!
                        double fO = EllipticalMask(x, y, 172, 204, 98, 92, -0.18, 0.35);
                        double fanO = EllipticalMask(x, y, 178, 286, 114, 74, 0.0, 0.28) * 0.90;
                        double handO = EllipticalMask(x, y, 195, 362, 34, 46, 0.0, 0.32) * 0.72;
                        faceProt[id] = Math.Max(fO, Math.Max(fanO, handO));
                    }
                } else {
                    if (isCounter) {
                        double ep = 0.0;
                        ep = Math.Max(ep, EllipticalMask(x, y, 546, 158, 30, 19, 0.44, 0.15));
                        ep = Math.Max(ep, EllipticalMask(x, y, 613, 190, 30, 19, 0.44, 0.15));
                        ep = Math.Max(ep, EllipticalMask(x, y, 570, 212, 28, 22, 0.40, 0.20));
                        eyeProt[id] = ep;
                        double headK = EllipticalMask(x, y, 575, 165, 132, 128, 0.35, 0.35);
                        double handK = EllipticalMask(x, y, 295, 290, 118, 122, -0.15, 0.32);
                        double accK  = Math.Max(Math.Max(EllipticalMask(x, y, 488, 286, 18, 18, 0.0, 0.25),
                                                         EllipticalMask(x, y, 598, 306, 18, 18, 0.0, 0.25)),
                                                Math.Max(EllipticalMask(x, y, 540, 290, 18, 18, 0.0, 0.25),
                                                         EllipticalMask(x, y, 512, 384, 26, 32, 0.0, 0.25)));
                        faceProt[id] = Math.Max(Math.Max(headK, handK), accK);
                    } else {
                        double ep = 0.0;
                        ep = Math.Max(ep, EllipticalMask(x, y, 546, 161, 30, 16, 0.44, 0.15));
                        ep = Math.Max(ep, EllipticalMask(x, y, 613, 193, 30, 16, 0.44, 0.15));
                        ep = Math.Max(ep, EllipticalMask(x, y, 574, 214, 24, 12, 0.40, 0.22));
                        eyeProt[id] = ep;
                        // Protect upper-right head, hat-pinching raised left hand, magnifying glass + holding right hand & gems!
                        double headK = EllipticalMask(x, y, 578, 168, 132, 128, 0.35, 0.35);
                        double hatH  = EllipticalMask(x, y, 695, 120, 58, 60, 0.0, 0.30);
                        double magK  = EllipticalMask(x, y, 312, 325, 86, 98, -0.25, 0.32);
                        double accK  = Math.Max(Math.Max(EllipticalMask(x, y, 488, 286, 18, 18, 0.0, 0.25),
                                                         EllipticalMask(x, y, 598, 306, 18, 18, 0.0, 0.25)),
                                                Math.Max(EllipticalMask(x, y, 540, 290, 18, 18, 0.0, 0.25),
                                                         EllipticalMask(x, y, 512, 384, 26, 32, 0.0, 0.25)));
                        faceProt[id] = Math.Max(Math.Max(headK, hatH), Math.Max(magK, accK));
                    }
                }
            }
        }

        // =========================================================================
        // CUT #1: MIRRORED DIAGONAL DRAMATIC KEY x SHADOW WEDGE (90 +/- 25 deg!)
        // =========================================================================
        double wedgeStr = isHanna ? 0.88 : 0.85;
        double shadowCalm = isHanna ? 0.42 : 0.36;
        double rimStr = 0.85;

        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                if (A[id] < 120) continue;
                double cr = R[id], cg = G[id], cb = B[id];
                double hh, ss, vv; RgbToHsv(cr, cg, cb, out hh, out ss, out vv);
                double nx = x / (double)w, ny = y / (double)h;

                if (isHanna) {
                    // Upper-Left Lit -> Lower-Right Deep Forest-Emerald Shadow Wedge (mirrors Hiro ~64 deg!)
                    double diag = 0.68 * nx + 0.72 * ny;
                    double wedge = SmoothStep(0.42, 0.94, diag) * (1.0 - faceProt[id]) * wedgeStr;
                    if (isCounter) {
                        double innerFanHandProt = EllipticalMask(x, y, 368, 345, 58, 56, 0.0, 0.35) * 0.45;
                        wedge *= (1.0 - innerFanHandProt);
                    }
                    double hipRoseM = EllipticalMask(x, y, 492, 530, 56, 52, 0.0, 0.32) * 0.80;
                    double rightTailM = SmoothStep(315.0, 520.0, x) * RectFeather(x, y, 310, 210, 760, 580, 28) * wedgeStr;
                    double effWedge = Clamp(Math.Max(wedge, Math.Max(rightTailM * 0.85, hipRoseM * 0.75)), 0.0, 1.0);

                    if (effWedge > 0.005) {
                        double calmAmt = shadowCalm * effWedge * SmoothStep(0.14, 0.45, vv);
                        cr = cr + (b4R[id] - cr) * calmAmt;
                        cg = cg + (b4G[id] - cg) * calmAmt;
                        cb = cb + (b4B[id] - cb) * calmAmt;

                        // Dark-floor guard prevents crushing already-dark bottom skirt velvet below ~0.07-0.08
                        double darkGuard = SmoothStep(0.08, 0.24, vv);
                        double wDim = effWedge * (0.28 + 0.72 * darkGuard);
                        bool isNeutralWhite = (vv > 0.35 && ss < 0.24);
                        if (isNeutralWhite) {
                            cr *= (1.0 - 0.41 * wDim);
                            cg *= (1.0 - 0.375 * wDim);
                            cb *= (1.0 - 0.405 * wDim);
                        } else {
                            cr *= (1.0 - 0.47 * wDim);
                            cg *= (1.0 - 0.35 * wDim);
                            cb *= (1.0 - 0.43 * wDim);
                        }
                        if (!isNeutralWhite && vv < 0.55) {
                            double sh, sss, sv; RgbToHsv(cr, cg, cb, out sh, out sss, out sv);
                            HsvToRgb(sh, Math.Min(0.86, sss + 0.10 * effWedge), sv, out cr, out cg, out cb);
                        }
                    }

                    // Upper-Left Warm Champagne-Lime Rim Kiss + Left-Side Emerald Skirt Bounce (mirrors Hiro_003!)
                    if (x < 290 && litRimDist[id] <= 14 && eyeProt[id] < 0.2) {
                        double rT = (1.0 - litRimDist[id] / 14.0);
                        double upperW = SmoothStep(270.0, 110.0, x) * SmoothStep(520.0, 120.0, y);
                        double rim = rT * rT * upperW * rimStr * 0.26;
                        cr = Clamp(cr + (1.00 - cr) * rim * 0.92, 0.0, 1.0);
                        cg = Clamp(cg + (0.99 - cg) * rim * 1.00, 0.0, 1.0);
                        cb = Clamp(cb + (0.84 - cb) * rim * 0.78, 0.0, 1.0);
                    }
                    if (x < 340 && y > 560) {
                        double leftSkirtBounce = SmoothStep(340.0, 130.0, x) * SmoothStep(560.0, 740.0, y) * rimStr;
                        if (leftSkirtBounce > 0.02) {
                            double sh, sss, sv; RgbToHsv(cr, cg, cb, out sh, out sss, out sv);
                            double lift = SmoothStep(0.05, 0.24, sv) * 0.055 * leftSkirtBounce;
                            HsvToRgb(LerpHue(sh, 126.0, 0.25 * leftSkirtBounce), Math.Min(0.86, sss + 0.08 * leftSkirtBounce), Clamp(sv + lift, 0.0, 1.0), out cr, out cg, out cb);
                        }
                    }
                } else {
                    // Upper-Right Lit -> Lower-Left Deep Midnight-Sapphire Velvet Wedge (matches Ema ~115 deg!)
                    double diag = 0.72 * (1.0 - nx) + 0.62 * ny;
                    double wedge = SmoothStep(0.50, 1.02, diag) * (1.0 - faceProt[id]) * wedgeStr;
                    double leftCloakM = RectFeather(x, y, 15, 130, 355, 480, 26) * (1.0 - faceProt[id]);
                    bool isWhitePiping = (vv > 0.68 && ss < 0.20 && y < 325 && x < 240);
                    if (isWhitePiping) leftCloakM *= 0.15;
                    double leftSkirtM = RectFeather(x, y, 285, 435, 515, 650, 28) * (1.0 - faceProt[id]);

                    double effWedge = Clamp(Math.Max(wedge, Math.Max(leftCloakM * 0.88 * wedgeStr, leftSkirtM * 0.65 * wedgeStr)), 0.0, 1.0);
                    if (effWedge > 0.005) {
                        double calmAmt = shadowCalm * effWedge * SmoothStep(0.14, 0.45, vv);
                        cr = cr + (b4R[id] - cr) * calmAmt;
                        cg = cg + (b4G[id] - cg) * calmAmt;
                        cb = cb + (b4B[id] - cb) * calmAmt;

                        cr *= (1.0 - 0.50 * effWedge);
                        cg *= (1.0 - 0.40 * effWedge);
                        cb *= (1.0 - 0.24 * effWedge);

                        double sh, sss, sv; RgbToHsv(cr, cg, cb, out sh, out sss, out sv);
                        if (sv < 0.52) {
                            HsvToRgb(LerpHue(sh, 224.0, 0.20 * effWedge), Math.Min(0.86, sss + 0.10 * effWedge), sv, out cr, out cg, out cb);
                        }
                    }

                    // Upper-Right Airy Cerulean Rim Glow + Right Bare-Thigh Atmospheric Sheen (matches Ema_003!)
                    if (x > 490 && y < 520 && litRimDist[id] <= 14 && eyeProt[id] < 0.2) {
                        double rT = (1.0 - litRimDist[id] / 14.0);
                        double posW = SmoothStep(490.0, 640.0, x) * SmoothStep(520.0, 90.0, y);
                        double rim = rT * rT * posW * rimStr * 0.26;
                        cr = Clamp(cr + (0.82 - cr) * rim * 0.78, 0.0, 1.0);
                        cg = Clamp(cg + (0.95 - cg) * rim * 0.94, 0.0, 1.0);
                        cb = Clamp(cb + (1.00 - cb) * rim * 1.00, 0.0, 1.0);
                    }
                    if (x > 500 && y > 460) {
                        double rightSheen = SmoothStep(500.0, 640.0, x) * SmoothStep(460.0, 650.0, y) * SmoothStep(870.0, 660.0, y) * rimStr;
                        if (rightSheen > 0.02) {
                            double sh, sss, sv; RgbToHsv(cr, cg, cb, out sh, out sss, out sv);
                            double lift = SmoothStep(0.14, 0.42, sv) * 0.065 * rightSheen;
                            HsvToRgb(LerpHue(sh, 218.0, 0.20 * rightSheen), sss, Clamp(sv + lift, 0.0, 1.0), out cr, out cg, out cb);
                        }
                    }
                }

                R[id] = Clamp(cr, 0.0, 1.0);
                G[id] = Clamp(cg, 0.0, 1.0);
                B[id] = Clamp(cb, 0.0, 1.0);
            }
        }

        // =========================================================================
        // CUT #2: SKIN-WEIGHTED COOL FOREHEAD BROW CAST SHADOW + TEMPLE DE-CLUTTER
        //         (100% STRICT ZERO-TOUCH ON eyeProt IRISES, LASHES & MOUTH!)
        // =========================================================================
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int id = y * w + x;
                if (A[id] < 160) continue;
                double wEyeFree = 1.0 - eyeProt[id];
                double cr = R[id], cg = G[id], cb = B[id];
                double hh, ss, vv; RgbToHsv(cr, cg, cb, out hh, out ss, out vv);

                if (isHanna) {
                    double browCy = isCounter ? 167.0 : 174.0;
                    double browM = EllipticalMask(x, y, 167, browCy, 65, 22, -0.20, 0.46) * wEyeFree;
                    if (browM > 0.01) {
                        double paleW = SmoothStep(0.48, 0.80, vv);
                        double skinBias = 0.55 + 0.45 * (1.0 - SmoothStep(0.18, 0.34, ss));
                        double sW = browM * paleW * skinBias * 0.88;
                        cr *= (1.0 - 0.165 * sW);
                        cg *= (1.0 - 0.185 * sW);
                        cb *= (1.0 - 0.100 * sW);
                    }
                    // Gentle temple-rose de-clutter right beside cheeks
                    double tOff = isCounter ? 0.0 : 6.0;
                    double leftTemple  = EllipticalMask(x, y,  66, 162 + tOff, 46, 56, 0.0, 0.38) * (1.0 - EllipticalMask(x, y, 152, 195 + tOff, 58, 52, -0.18, 0.30));
                    double rightTemple = EllipticalMask(x, y, 254, 148 + tOff, 44, 52, 0.0, 0.38) * (1.0 - EllipticalMask(x, y, 185, 190 + tOff, 56, 50, -0.18, 0.30));
                    double tM = Math.Max(leftTemple, rightTemple) * 0.85 * wEyeFree;
                    if (tM > 0.01) {
                        double th, ts, tv; RgbToHsv(cr, cg, cb, out th, out ts, out tv);
                        bool isBrightYellowRose = (th >= 20 && th <= 68 && ts > 0.35 && tv > 0.52);
                        double dim = isBrightYellowRose ? 0.22 * tM : 0.14 * tM;
                        double desat = isBrightYellowRose ? 0.24 * tM : 0.10 * tM;
                        HsvToRgb(th, Clamp(ts * (1.0 - desat), 0.0, 1.0), Clamp(tv * (1.0 - dim), 0.0, 1.0), out cr, out cg, out cb);
                    }
                    // Whisper-soft under-eye rose cheek mist
                    double cheekL = EllipticalMask(x, y, 126, 224 + tOff, 30, 18, -0.18, 0.50);
                    double cheekR = EllipticalMask(x, y, 212, 208 + tOff, 30, 18, -0.18, 0.50);
                    double cM = Math.Max(cheekL, cheekR) * wEyeFree * 0.70;
                    if (cM > 0.02 && vv > 0.76 && ss < 0.28) {
                        double mw = cM * 0.085;
                        cr = Clamp(cr + 0.02 * mw, 0.0, 1.0);
                        cg = Clamp(cg - 0.09 * mw, 0.0, 1.0);
                        cb = Clamp(cb - 0.04 * mw, 0.0, 1.0);
                    }
                } else {
                    double browCy = isCounter ? 151.0 : 154.0;
                    double browM = EllipticalMask(x, y, 591, browCy, 60, 22, 0.44, 0.48) * wEyeFree;
                    if (browM > 0.01) {
                        double paleW = SmoothStep(0.50, 0.80, vv);
                        double skinBias = 0.58 + 0.42 * (1.0 - SmoothStep(0.18, 0.34, ss));
                        double sW = browM * paleW * skinBias * 0.65;
                        cr *= (1.0 - 0.125 * sW);
                        cg *= (1.0 - 0.125 * sW);
                        cb *= (1.0 - 0.045 * sW);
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

[ManosabaDiagonalSculptor]::Sculpt($PortraitPath, $OutPath, $Profile)
Write-Host ("[OK] Diagonal Light + Brow Sculpt ({0}): {1} -> {2}" -f $Profile, (Split-Path $PortraitPath -Leaf), $OutPath)

if ($RebuildLumShadow) {
    $lumScript = Join-Path $PSScriptRoot "build-lum-shadow.ps1"
    if (!(Test-Path $lumScript)) { throw "build-lum-shadow.ps1 not found at $lumScript" }
    & $lumScript -PortraitPath $OutPath
}
