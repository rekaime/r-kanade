# Manosaba Cut-In Style DNA — Measured Reference Data & Character Formulas (`v12.0`)

## 1. Paired `Daily → Cut-In` & Color-Block Quantitative Ground Truth

Measured by `scripts/audit-cutin-style.ps1` and full-pixel HSV/Luma decomposition on unpacked Native-2K official assets (`ema_002/003` `1472×2048`, `hiro_001/003` `1556×2048`) vs locked **Tono Hanna Dual Poses** and **Tachibana Sherry Dual Poses (`V4-H1 + V2`)**:

| Sample | Vertical `B1..B5` | `SpotRatio` | `HeadBright` | `Mid[0.3–0.7]` | `FlatInterior` | `HardEdge` | `Skin(R-B)` |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `Ema_Daily` | `[0.70,0.50,0.40,0.48,0.48]` | `1.55×` | `43.8%` | — | — | `24.5%` | `9.2` |
| **`Ema_CutIn_003` (Official)** | **`[0.55,0.58,0.23,0.14,0.28]`** | **`2.56×`** | **`82.5%`** | **`19.7%`** | **`58.8%`** | **`18.5%`** | **`18.5`** |
| `Hiro_Daily` | `[0.28,0.21,0.16,0.14,0.14]` | `1.88×` | `77.9%` | — | — | `6.4%` | `8.7` |
| **`Hiro_CutIn_003` (Official)** | **`[0.23,0.29,0.12,0.08,0.08]`** | **`2.50×`** | **`86.0%`** | **`18.9%`** | **`63.5%`** | **`5.0%`** | **`17.8`** |
| `Hanna_Daily` (`angry2`) | `[0.57,0.63,0.54,0.55,0.60]` | `1.02×` | `29.7%` | `33.2%` | `53.3%` | `33.9%` | `25.9` |
| `Sherry_Daily` | `[0.53,0.48,0.44,0.45,0.38]` | `1.25×` | `56.2%` | `22.7%` | — | `22.7%` | `13.0` |
| **`Hanna_Counter_Final` (Locked)** | **`[0.56,0.58,0.50,0.16,0.09]`** | **`2.23×`** | `54.1%` *(white fan in B2)* | **`23.7%`** | `35.9%` *(native)* | `23.3%` | **`17.2`** |
| **`Hanna_Dodge_Final` (Locked)** | **`[0.55,0.66,0.47,0.16,0.08]`** | **`2.33×`** | `65.9%` *(white fan at chin)* | **`22.1%`** | `34.9%` *(native)* | `22.7%` | **`21.1`** |
| **`Sherry_Counter_V2_Final` (Locked)** | **`[0.48,0.38,0.18,0.12,0.13]`** | **`3.37×`** | **`88.9%`** | **`22.3%`** | **`43.6%`** | **`18.1%`** | **`19.7`** |
| **`Sherry_Dodge_V2_Final` (Locked)** | **`[0.51,0.29,0.17,0.11,0.11]`** | **`3.95×`** | **`85.1%`** | **`21.0%`** | **`46.4%`** | **`16.3%`** | **`17.6`** |

### Inverted S–V & Global Signature Surface Filter Ground Truth
- **Darkest Band (`V ∈ [0.0, 0.15]`)**: Official Ema `41.0%` (`MeanSat = 0.73`), Locked Hanna `39.2%` (`MeanSat = 0.71`), **Locked Sherry V2 Counter `32.7%` / Dodge `35.9%` (`MeanSat = 0.74`, `98%` pixels `S ≥ 0.45`)**.
- **Brightest Band (`V ∈ [0.88, 1.0]`)**: Official Ema `MeanSat = 0.14`, **Locked Sherry V2 `MeanSat = 0.14`** (ultra-clean low-sat porcelain face/highlights).
- **Surface Filter RGB Bias**:
  - **Ema `003`**: White Cloth `RGB(199, 167, 202)` (`R-G=+26..+32` lilac-pink veil); Dark Cloth `RGB(36, 33, 56)` (`B-R=+12` indigo-violet).
  - **Hiro `003`**: White Cloth `RGB(224, 175, 200)` (`R-G=+49` rose veil); Dark Cloth `RGB(64, 15, 38)` (`R-G=+50` deep burgundy-crimson).
  - **Hanna Final**: Eliminates all stray cold steel-blue (`Hue 170°–275°`), shifting white ruffles to crisp pale ivory-sage (`S ≤ 0.16`) and dark velvet/bottom roses to deep forest-emerald charcoal (`G > B > R`).
  - **Sherry V2 Final**: Eliminates all Ema-leaked stray pink hair tips & pink-lilac white cloth veils (`Violet: 6.9% → 1.1% / 0.5%`), aligning white cloth shadow veil to official `sherry_01_normal` **icy-cerulean (`B-R = +18.1, R-G = +0.1`)** and dark cloth to **deep midnight-sapphire velvet (`MeanS = 0.69, B-R = +29.9`)**.

- **Official-Spec `*_lum.png` & `*_shadow.png` Layer Ground Truth** (reproduced via `scripts/build-lum-shadow.ps1`):
  | Texture | Official `Ema` | Official `Hiro` | **Upgraded Hanna (`v10.3`)** | **Upgraded Sherry (`v10.3`)** |
  | :--- | :---: | :---: | :---: | :---: |
  | `*_lum.png` (`512px` H, `pad=20`) | `384×512`, `MeanA=227` (`7px` edge) | `404×512`, `MeanA=238` (`2px` edge) | `435×512`, **`MeanA=230–232`** (`dilate=5, blur=2×2`) | `511×512`, **`MeanA=231–232`** (`dilate=5, blur=2×2`) |
  | `*_shadow.png` (`512px` H, `pad=4`) | `372×512`, `MeanA=228` | `408×512`, `MeanA=238` (`3px` hard) | `430×512`, **`MeanA=235–237`** (`blur=1×1`) | `511×512`, **`MeanA=242`** (`blur=1×1`) |
  | Runtime `LumTint` (`alpha=0.75`) | `(1.00, 0.76, 1.00)` | `(1.00, 0.43, 0.45)` | **`#B3FF61` (`0.700, 1.000, 0.380`)** | **`#61C2FF` (`0.380, 0.760, 1.000`)** |
  | Runtime `lumScale / shadowScale` | `1.120× / 1.007×` | `1.108× / 0.963×` | **`1.0847× (512/472) / 1.0159× (512/504)`** | **`1.0847× (512/472) / 1.0159× (512/504)`** |

---

## 2. Native-2K Face Luminance & 6-Layer Eye Anatomy Ground Truth (`ema_003` `1472×2048`)

### A. Face Luminance Cap (`PureWhite < 2%` Law)

| Sample | Face Skin `MeanRGB` | `Luma Mean` | `P25 / P50 / P90` | **`PureWhite (RGB ≥ 248)`** |
| :--- | :---: | :---: | :---: | :---: |
| Official `Ema_002` | `(240, 218, 233)` | `226.3` | `202 / 239 / 248` | **`1.6%`** |
| Official `Ema_003` | `(242, 219, 233)` | `227.4` | `207 / 239 / 248` | **`2.0%`** |
| Official `Hiro_001` | `(251, 223, 233)` | `232.7` | `233 / 238 / 245` | **`0.4%`** |
| Official `Hiro_003` | `(251, 226, 234)` | `234.2` | `234 / 240 / 245` | **`0.4%`** |
| **`Hanna_Counter_Final` (Locked)** | **`(241, 215, 207)`** | **`222.0`** | **`220 / 229 / 234`** | **`0.1%` PASS** |
| **`Hanna_Dodge_Final` (Locked)** | **`(240, 217, 210)`** | **`223.1`** | **`221 / 229 / 237`** | **`0.7%` PASS** |
| **`Sherry_Counter_V2_Final` (Locked)** | **`(222, 216, 229)`** | **`219.3`** | **`211 / 225 / 235`** | **`1.4%` PASS** |
| **`Sherry_Dodge_V2_Final` (Locked)** | **`(222, 215, 228)`** | **`218.8`** | **`212 / 224 / 233`** | **`1.0%` PASS** |

### B. Pixel-Verified 6-Layer Eye Ratios (`ema_003.png` Left Eye Grid)

| Eye Layer | Measured `ema_003` Sample | Exact HSV / Luma | Design Rule for Custom Characters |
| :--- | :--- | :---: | :--- |
| **1. Face Cheek Skin** | `#FFEFF7` `(255,239,247)` | `S=0.06, V=1.00, L=245` | Baseline clean velvety skin |
| **2. Sclera (Eye White)** | Inner `#FFEBF0` / Outer `#FFDBDE` | `S=0.08–0.14, V=1.00, L=230–242` | **Unpainted clean flesh-tone** (NO `#FFFFFF`, NO muddy grey!) |
| **3. Eyeball Rough Rim (`E1`)** | Flanks `#B14252`/`#8F242F` → Bot `#F25777` | `S=0.63–0.75, V=0.56–0.69 → 0.95` | **Extract REAL contour from Native-2K `ema_003` (`Eye A: cx=869.5, cy=473.5, rx=35.5, ry=28.5, tilt=+11°`)** & hue-translate (`templateR=89.5`) — ZERO procedural rings/dots! |
| **4. Iris Base Wash (Lower)** | `#FF8AAA` `(255,138,170)` | **`S=0.46, V=1.00`**, `L=177` | **High-Value, airy medium-low Sat pastel wash** |
| **5. Upper Cool Shadow** | `#C77BA5` / `#BE7EA7` | **`S=0.34–0.38, V=0.75–0.78`**, `L=150` | **Hue-shifted 60°–115° toward cool blue** (NEVER neutral grey!) |
| **6. Floating Oval Pupil** | Center `#FF5190` / Edge `#F45D96` | **`S=0.68, V=1.00`**, `L=140` | **Keep HIGH Value, jump strictly in Saturation**, soft edge, ZERO black! |

---

## 3. Controlled Probe A / B / C Falsification Evidence

| Candidate | Input `ImagePaths` Strategy | `SpotRatio` | `HeadBright` | `HardEdge` | `Skin(R-B)` | Verdict |
| :--- | :--- | :---: | :---: | :---: | :---: | :--- |
| `Old_Stage3_Cel` | Locked cel lineart → 2048px sharpening tiles | `1.19×` | `40.2%` | `24.9%` | `28.6` | **FAIL**: Modern Pixiv cel-art; sunlit thighs brighter than head. |
| `Probe_B_BlurredV4` | `official_style_master` + `160px blurred V4` + `swatch_card` | `1.41×` | `60.8%` | `22.2%` | `14.0` | **FAIL**: Sharp cel raster + swatch triggered cel-trace lock. |
| `Probe_C_SwatchCard` | `official_style_master` + `6-panel daily swatch_card` | `1.31×` | `40.0%` | `20.5%` | `18.1` | **FAIL**: Upright daily panels pulled posture vertical. |
| **`Probe_A_v3_PureStyle`** | **`official_style_master_full.png` ONLY** | `1.60×` | **`85.9%`** | **`16.5%`** | **`15.6`** | **PASS**: Unlocked genuine native Manosaba brushwork. |
| **`v9.4B_Native_SoftBP`** | **Native-2K `ema_003+hiro_003` + `r=2px` color-cleaned soft layout + 6-Step Eye** | **`2.22×`** | `55.3%` *(fan)* | `22.7%` | **`18.3`** | **LOCKED FINAL**: Exact 3.5-head 3/4 pose + 100% canonical costume + native dry-brush + exact 6-step eye! |

---

## 4. Per-Character Production Formulas (`v10`)

### A. 远野汉娜 (Tono Hanna — `HeroId = 305`, Prisoner 668) — **BOTH POSES FINAL LOCKED (`E1 Real-Contour + Compact Fan`)**
- **2-Hue Convergence**: **Forest/Emerald Green + Champagne/Cream Gold** (zero stray cobalt/steel blue!).
  - Velvety Dark Velvet & Bottom White-Rose Shadows: Deep saturated forest-emerald charcoal (`#0A2417`–`#163F26`, `G > B > R`).
  - White Ruffle Blouse & Lace Trim: Crisp shadowed ivory-sage WHITE (`S ≤ 0.14–0.16`, never green cabbage).
  - Hair & Hair AO: Creamy butter-blond main locks (`#FDE9CE`) + **flat graphic emerald-lime / sage-olive AO blocks** under bonnet brim, behind neck/ears, and twin-tail inner crevices.
- **Locked `E1` 6-Step Eye Formula**:
  - Upper Lashes: Native-2K serrated dry-brush dark charcoal-umber + vivid emerald-lime crevice occlusion wedge (`#3AC446`) on BOTH Counter and Dodge (Dodge upgraded via dedicated 1024 Native-2K lash tile!).
  - Sclera: Clean unpainted face flesh (`#F8E5E6`).
  - Eyeball Rough Rim (`E1`): Direct bilinear transplant of Native-2K `ema_003` Eye A real artist contour (`H=120°+20°·dk, S=0.62+0.08·dk, V=0.82-0.52·dk`, mirrored per eye, `templateR=89.5`).
  - Iris Base: Warm luminous pastel chartreuse-emerald (`H=94°→90°, S=0.45, V=0.96`).
  - **Upper Cool Hue-Shifted Shadow**: **Cool dusky slate-blue (`H=210°, S=0.35, V=0.62`)** wrapping upper hemisphere (`sphY = ey - 0.22·ex²`).
  - Floating Oval Pupil: Soft watercolor-feathered pure luminous emerald (`H=118°, S=0.72, V=0.92`) with feather-soft edge kiss (`H=124°, S=0.80, V=0.78`), ZERO black!
- **Canonical Costume & Dual-Pose Truth**:
  - White-flower choker, olive scalloped gold-chain collar, charcoal-and-white ruffled capelet, large olive waist bow, tiered bell sleeves, asymmetric olive/black skirt with golden hip rose & deep-shadowed bottom rose hem, ornate olive lace bonnet with yellow/black/white/ivory-sage roses & white wings, **NON-FOLDING pointed white peach-blush lotus-petal feather fan** with **compact smooth unribbed warm kraft-beige base + leafy olive vine + stout broad flat-cut trapezoidal handle tail** (`ArmR03`/`ArmR04` verified: ZERO folding ribs, ZERO wooden stick!).
  - **Counter (`hanna_003_counter`, LOCKED FINAL, `768×917`)**: Coherent 3/4 left-facing side-turn, right hand arched gracefully on hip, left hand gripping compact smooth unribbed fan base right against the olive vine with stout broad flat-cut trapezoidal handle tail peeking cleanly between thumb & curled fingers, fierce scolding coral mouth (`Spot=2.23×`, `Mid=23.7%`, `P50=229`, `PureWhite=0.1%`).
  - **Normal Dodge (`hanna_002_dodge`, LOCKED FINAL, `768×917` shared 0px-drift bbox)**: Derived via Phase 5 differential + dedicated Native-2K dry-brush lash tile + `E1` real Ema-2K eye contour — identical outfit/face/eyes (`P50=229`, `PureWhite=0.7%`), right hand supporting left elbow, left hand raising lotus fan half-veiling aloof cool gaze (`Spot=2.33×`, `Mid=22.1%`).

### B. 橘雪莉 (Tachibana Sherry — `HeroId = 306`, Prisoner 667) — **BOTH POSES FINAL LOCKED (`V4-H1 + V2 Cerulean/Sapphire Color-Block + E1 Real-Contour`)**
- **2-Hue Convergence**: **Pure Cerulean Sky-Blue / Deep Midnight-Sapphire (`H ≈ 208°–230°`) + Luminous Warm Amber-Gold (`H ≈ 32°–48°`)** — **ZERO Ema pink/magenta hair tips & ZERO muddy warm-brown cloak haze!**
  - Velvety Darks (`Dk0 = 32.7% / 35.9%, MeanS = 0.74`): Deep saturated midnight-sapphire velvet (`H ≈ 221°–228°`) on cape, Sherlock hat crown/brim, black ruffled petticoat, seamless full-height right thigh-high stocking, and winged satchel.
  - White Cloth Surface Veil: Crisp **icy-cerulean shadow veil** (`B > G ≥ R`, `B-R = +18.1, R-G = +0.1` matching official `sherry_01_normal` `+14.1`) on blouse sleeves, cuffs, sailor collar, cloak lapels, and white hat ribbons; shadowed bare left leg pulled cleanly into cool twilight sapphire-slate (`Mid = 21.0%–22.3%`).
  - Hair & Hair AO: Radiant **pure sky-cerulean blue bob (`H ≈ 208°–218°`, `CoolBlueHair = 23.7%–26.3%`)** with looped left side braid + **flat graphic royal-cerulean / deep cobalt AO color-blocks (`H ≈ 211°–222°`)** under hat brim, behind neck/ears, and inside braid recesses — **0% stray pink hair tips**.
- **Locked `E1` 6-Step Eye Formula (Amber-Gold × Slate-Indigo on ~32° Tilted-Up 3/4 Head, `ang = -0.45`)**:
  - Upper Lashes: Native-2K serrated dry-brush dark charcoal-umber + crisp **royal-cerulean (`H=210°`) crevice-only occlusion wedge** strictly where blue bangs cross the upper lash ridge (2px contiguous upward lash scanner protects half-lidded Dodge lashes with 0% overwrite!).
  - Sclera: Clean unpainted velvety face flesh (`PureWhite = 1.0%–1.4%`); **`E1` Real Native-2K `ema_003` Studio Contour Transplant** hue-translated to warm umber-amber flanks → broken honey-gold bottom (`H = 38° - 18°·dk, S = 0.72 + 0.10·dk, V = 0.82 - 0.56·dk`, mirrored per eye, `templateR = 89.5`).
  - Iris Base: Warm luminous pastel honey-amber (`H = 45°→40°, S = 0.52→0.48, V = 0.99`).
  - **Upper Cool Hue-Shifted Shadow**: **Cool dusky slate-indigo (`H = 230°, S = 0.40, V = 0.58`)** wrapping upper hemisphere (`sphY = ey - 0.22·ex²`).
  - Floating Oval Pupil: Soft watercolor-feathered luminous tangerine-gold (`H = 32°, S = 0.80, V = 0.98`) with feather-soft warm-amber perimeter kiss (`H = 24°, S = 0.85, V = 0.82`), ZERO black!
- **Canonical Costume & Dual-Pose Truth (`886×887` Shared 0px-Drift Bbox)**:
  - **H1 Sherlock Hat**: Right-sweeping dark sapphire-charcoal brim + left blue-white plaid crown topped with snowy-white pigeon doll (pale-blue neck bow) + large white ribbon bow + bronze-gem striped rosette & gold pearl bead chain + twin fluttering white ribbons; twin right-bangs bows (upper warm tan/bronze, lower black); navy neck bow with bronze gem + 2-chevron sky-blue sailor tie; scalloped tan-trimmed slate-grey vest with 2 stacked bronze-gem bows; single midnight-sapphire winged cloak with bold white front lapels, twin white angel-wing shoulder pins, and single white outer hem piping stripe; turned-back bronze-button cuffs on both wrists; horizontal winged black crossbody satchel; cerulean-indigo plaid pleated skirt + black ruffled petticoat + seamless full-height dark right thigh-high stocking (ZERO stripes!) + twilight-shadowed bare left leg.
  - **Counter (`sherry_003_counter`, LOCKED FINAL, `886×887`)**: V4 wide-angle dynamic 3/4 tilted-up pose, foreground 5-finger pointing finger-gun (`Bang!`), left hand gripping cloak wing cleanly with zero clipping, wide-eyed fanged bright shout (`Spot = 3.37×`, `HeadBright = 88.9%`, `Mid = 22.3%`, `Skin(R-B) = 19.7`, `P50 = 225`, `PureWhite = 1.4%`).
  - **Normal Dodge (`sherry_002_dodge`, LOCKED FINAL, `886×887` shared 0px-drift bbox)**: Phase 5 paired differential + Native-2K dry-brush half-lidded lash tile + `E1` real contour + V2 cerulean/sapphire remaster + 1:1 hole-free Alpha transfer (including cleared raised left-arm crook hole!); left hand cleanly pinching H1 right-sweeping dark hat brim, right hand holding canonical round silver magnifying glass decorated with dark navy bow & bronze gem right under lens rim, sleek half-lidded gaze & closed cheeky cat smirk (`Spot = 3.95×`, `HeadBright = 85.1%`, `Mid = 21.0%`, `Skin(R-B) = 17.6`, `P50 = 224`, `PureWhite = 1.0%`).

---

## 5. Native-2K 5-Zone Regional Linework, Seam Transition & 8-Band Global Veil Ground Truth (`v11.0`)

Measured directly on unpacked Native-2K `RefuteCutIn_Ema_003` (`1472×2048`) & `Hiro_CutIn_003` (`1556×2048`) vs pre-polish locked `Hanna_003` & `Sherry_003 V2`:

### A. 5-Zone `Ink%`, Ink Color (`H, S, V`) & Local Gradient (`AvgGrad`) Matrix

| Anatomical Zone | Official `Ema_003` | Official `Hiro_003` | Pre-Polish `Hanna_003` | Pre-Polish `Sherry_003 V2` | Target Seam Rule (`v11.0`) |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **Zone 1: Head / Hair / Hat** | `Ink=10.5%`, `V=0.32` (`H=335°`), `Grad=0.083` | `Ink=8.1%`, `V=0.30` (`H=346°`), `Grad=0.050` | `Ink=23.1%`, `V=0.21`, `Grad=0.211` | `Ink=25.2%`, `V=0.24`, `Grad=0.200` | Soften hair interior dark ink (`V→0.25–0.32`), add `14–22px` skin-bleed bang tips & soft hat shadow |
| **Zone 2: Hands / Neck / Skin** | `Ink=14.5%`, `V=0.24` (`H=320°`), `Grad=0.080` | `Ink=9.0%`, `V=0.32` (`H=342°`), `Grad=0.050` | `Ink=19.3%`, `V=0.20`, `Grad=0.123` | `Ink=16.7%`, `V=0.22`, `Grad=0.100` | Thin colored finger ink (`V=0.24–0.30`) + align palm shadow hue with adjacent white cuff veil |
| **Zone 3: Upper Garment** | `Ink=15.6%`, `Mid=18%`, `Grad=0.077` | `Ink=8.3%`, `Mid=15%`, `Grad=0.044` | `Ink=19.6%`, **`Mid=31%`**, `Grad=0.121` | `Ink=17.8%`, `Mid=22%`, `Grad=0.096` | Calm 2-plane flat white cloth (`Mid≤20%`) + soft dark velvet sheen |
| **Zone 4: Skirt / Waist / Lace** | **`Ink=5.0%`**, `DkS=0.77`, **`Grad=0.022`** | **`Ink=0.8%`**, `DkS=0.82`, **`Grad=0.011`** | `Ink=11.4%`, `DkS=0.68`, `Grad=0.053` | `Ink=10.0%`, `DkS=0.74`, `Grad=0.049` | **Lower-body outline dissolution (`Ink≤5%`)** + velvet veil over upper/mid skirt & luminous hem bounce |

### B. Full-Portrait Seam Physics (`ColoredInk%`, `PitchBlackInk%`, `PaperGrain`)

| Metric | Official `Ema_003` (2K) | Official `Hiro_003` (2K) | Pre-Polish `Hanna_003` | Pre-Polish `Sherry_003 V2` | Target Direction |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **`ColoredInk` (`S≥0.35, V≥0.18`)** | **`45.8%`** | **`58.2%`** | `36.7%` | `39.1%` | Lift pitch-black interior ink toward **`≥45%`** |
| **`PitchBlackInk` (`V<0.14`)** | **`33.3%`** | **`31.8%`** | `42.3%` | `40.4%` | Suppress below **`≤34%`** (protecting `E1` lashes!) |
| **`PaperGrain` (Flat Interior Laplacian)** | **`0.0031`** | **`0.0023`** | `0.0066` | `0.0065` | Edge-preserving flat-interior smooth toward **`≤0.0040`** |

### C. 8-Band Vertical Global Atmospheric Veil Profile (`Band 1: 0% Top` → `Band 8: 100% Bottom`)

| Band | Official `Ema_003` (`MeanV` / `HiRGB`) | Official `Hiro_003` (`MeanV` / `MeanS` / `DkRGB`) | Pre-Polish `Hanna_003` | Pre-Polish `Sherry_003 V2` |
| :--- | :---: | :---: | :---: | :---: |
| **B2 (`12–25%` Head)** | `0.75` · `(220,202,224)` | `0.47` · `S=0.44` · `(45,28,39)` | `0.73` · `(223,207,175)` | `0.57` · `(199,200,219)` |
| **B4 (`37–50%` Chest)** | `0.48` · `(222,180,207)` | `0.29` · `S=0.62` · `(46,18,35)` | `0.61` · `(216,202,187)` | `0.38` · `(162,161,199)` |
| **B5 (`50–62%` Waist)** | `0.17` · `(167,137,187)` | `0.24` · `S=0.72` · `(36,11,29)` | **`0.45` *(pre-cliff!)*** | `0.20` · `(119,141,191)` |
| **B6 (`62–75%` Upper Skirt)** | `0.21` · `(136,133,181)` | `0.19` · `S=0.81` · `(36, 7,28)` | **`0.18` *(cliff Δ=-0.27!)*** | `0.22` · `(98,110,168)` |
| **B7 (`75–87%` Lower)** | `0.29` · `(124,127,173)` | `0.21` · **`S=0.86`** · `(40, 6,32)` | `0.11` · `S=0.66` *(flat dark)* | `0.28` · `S=0.59` |
| **B8 (`87–100%` Hem)** | `0.45` · `(125,127,172)` | `0.24` · **`S=0.87`** · `(44, 5,39)` | `0.10` · `S=0.67` *(no bounce)* | `0.25` · `S=0.68` |

### D. Stage 22–23 Full 4-Portrait Regional Seam Polish Verification (`scripts/polish-regional-seams.ps1`, `v11.2`)

Non-destructive validation across ALL 4 locked poses (`hanna_003_counter`, `hanna_002_dodge`, `sherry_003_counter`, `sherry_002_dodge`) compared against Official Native-2K `Ema_003/002` & `Hiro_003/001`:

| Portrait (`BEFORE → AFTER`) | `AlphaDiff` / `Face PureWhite` | `HeadBright` / `Spot` | `HardEdge` / `Flat` | `512px ColInk/Blk` | Native `PaperGrain` | `Z4 Skirt Ink%` / `Grad` | Gate Verdict |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **Official `Ema_003 / 002`** | `2.0% / 1.6%` | `82.4% / 82.5%` · `2.56×` | `18.7%` / `53.9%` | `39.7% / 38.0%` | `0.0031` | `5.0%` / `0.022` | Reference |
| **Official `Hiro_003 / 001`** | `0.4% / 0.4%` | `85.8% / 80.8%` · `2.49×` | `5.0%` / `67.0%` | `59.8% / 25.3%` | `0.0023` | `0.8%` / `0.011` | Reference |
| **`Hanna_003_Counter`** | **`0 px`** / **`0.00%`** | `54.1% → 65.1%` *(fan in B2–3)* · **`2.57×`** | **`23.3% → 18.6%`** / `40.8%` | **`32.0%/42.1% → 39.3%/31.7%`** | **`0.0066 → 0.0035`** | **`8.0% → 4.0%`** / `0.024` | **PASS** *(fan + B5 hair/rose)* |
| **`Hanna_002_Dodge`** | **`0 px`** / **`0.00%`** | **`65.9% → 78.5%`** · **`2.73×`** | **`22.7% → 17.6%`** / `40.6%` | **`30.2%/40.7% → 39.0%/27.8%`** | **`0.0073 → 0.0037`** | **`7.8% → 3.8%`** / `0.025` | **6/7 PASS** *(B5 hair/rose `0.24`)* |
| **`Sherry_003_Counter`** | **`0 px`** / **`1.16%`** | **`89.0%`** · **`3.58×`** | **`18.1% → 16.4%`** / **`50.1%`** | **`38.6%/40.6% → 54.9%/24.7%`** | **`0.0065 → 0.0035`** | **`11.4% → 4.8%`** / `0.032` | **7/7 PASS** |
| **`Sherry_002_Dodge`** | **`0 px`** / **`0.55%`** | **`85.2%`** · **`4.18×`** | **`16.3% → 14.7%`** / **`52.9%`** | **`40.1%/39.3% → 54.5%/24.7%`** | **`0.0059 → 0.0033`** | **`11.0% → 4.9%`** / `0.032` | **7/7 PASS** |

- **Additional Verified Counter Wins**: `Hanna_003 Z3 Waist Grad`: `0.120 → 0.077` (exact match to Official `Ema_003 = 0.077`!); `Sherry_003 Z2 Pointing Hand Ink V`: `0.17 → 0.24` (`Grad: 0.085 → 0.073`, warm plum-mauve thin finger ink bridged seamlessly into icy-cerulean cuff!).
- **Tier 2 Blind-A/B Rejection Record (`Hanna Waist 320×320 → 1024`)**: Generative repaint softened lace into 2-plane washes, but **erased canonical scalloped lace loops** (breaking Counter↔Dodge twin consistency) and **rebounded waist brightness** back into a Notan cliff → rejected in favor of zero-drift Tier 1 `scripts/polish-regional-seams.ps1`.

---

## 6. Macro Style-Perception Ground Truth & Full 4-Portrait `v12.0` Verification (`scripts/audit-style-perception.ps1` + `scripts/sculpt-diagonal-lighting.ps1`)

Measured across all 4 archived `v12.0` poses (`AlphaDiff = 0 px`, **28/28 `audit-cutin-style` ALL PASS**) alongside Official Native-2K `Ema_003` & `Hiro_003`:

| Sample | `audit-cutin-style` Gate | `HeadBright` / `Spot` | `HardEdge` / `Flat` | `WaistCliff` | `Shapes` / `Top3Rest` | `DirAngle` (`90°`=Vert) | `Focus/Sec` Lost-Found | `ForeDrop` (Brow) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **Official `Ema_003`** | `7/7 PASS` | `82.4%` · `2.56×` | `18.7%` / `53.9%` | `0.00` | `22` / `58.3%` | **`115.0°`** (`+25.0°`) | **`2.91×`** (`5.8%`) | **`35.6`** |
| **Official `Hiro_003`** | `7/7 PASS` | `85.8%` · `2.49×` | `5.0%` / `67.0%` | `0.05` | `11` / `93.4%` | **`64.1°`** (`-25.9°`) | **`8.12×`** (`1.1%`) | `16.2` |
| **`Hanna_003_Counter` (`v12.0`)** | **`7/7 PASS`** | **`84.0%`** · **`2.96×`** | **`15.3%`** / `44.5%` | **`0.17`** | `29` / **`66.3%`** | **`78.2°`** (`-11.8°`) | **`3.25×`** (`4.9%`) | **`33.4`** |
| **`Hanna_002_Dodge` (`v12.0`)** | **`7/7 PASS`** | **`89.1%`** · **`3.15×`** | **`14.4%`** / `44.3%` | **`0.18`** | **`22`** / **`67.0%`** | **`72.4°`** (`-17.6°`) | **`3.03×`** (`4.6%`) | `44.4` *(white fan in cheek box)* |
| **`Sherry_003_Counter` (`v12.0`)** | **`7/7 PASS`** | **`88.9%`** · **`4.26×`** | **`15.6%`** / `52.6%` | **`0.00`** | **`23`** / **`66.1%`** | `91.2°` *(left finger-gun focal)* | **`3.82×`** (`4.0%`) | **`32.9`** |
| **`Sherry_002_Dodge` (`v12.0`)** | **`7/7 PASS`** | **`85.3%`** · **`4.96×`** | **`14.0%`** / **`55.5%`** | **`0.00`** | **`20`** / **`76.6%`** | **`106.3°`** (`+16.3°`) | **`3.31×`** (`4.1%`) | **`32.3`** |
