---
name: manosaba-cutin-style
description: >-
  Reproduces the authentic gothic hand-painted watercolor art style, dry-brush linework,
  6-step minimalist eye grammar, and HSV color-block logic of《魔法少女的魔女审判 / Manosaba》
  official objection cut-in illustrations (`ema_001/002/003`, `hiro_001/002/003`) when
  generating or auditing custom character cut-in portraits (such as Tono Hanna and Tachibana
  Sherry) for ManosabaRefuteCutInMod. Use this skill whenever extracting Manosaba style
  features, prompting image generation for Hanna/Sherry cut-ins, refining eyes/lashes/hair-AO,
  debugging "cel-anime / AI marble eye / blown-white face" drift, or running automated Notan
  and color-block audit gates.
---

# Manosaba Cut-In Art Style & Color-Block Generation Skill (`v12.1` Consolidated)

This skill encodes the empirically verified **Native-2K Art Style DNA**, **4 Quantitative HSV Color-Block Laws**, **6-Step Minimalist Eye & Lash×Hair Occlusion Grammar (with E1 Native-2K Real Studio-Artist Contour Transplant)**, **5 Regional Coloring, Colored-Ink & Seam-Transition Laws**, **3 Macro Style-Perception Laws (`90°±25°` Diagonal Lighting, Lost-and-Found Hierarchy & Gothic Brow Depth)**, **Zero-Regression Production Pipeline**, and **Automated Audit Gates** validated end-to-end on BOTH **Tono Hanna Dual Poses (`hanna_003` + `hanna_002`)** and **Tachibana Sherry Dual Poses (`sherry_003` + `sherry_002`)** alongside official `ema_001–003` and `hiro_001–003`.

> Full measured datasets (Native-2K Ema 6-layer eye HSV samples, 4-row S–V distributions, Probe A/B/C falsification matrix, and per-character Hanna & Sherry recipes) live in [references/style-dna-metrics.md](./references/style-dna-metrics.md).

---

## 1. The 4 Quantitative HSV Color-Block Laws (Empirically Proven on Native-2K Official Cut-Ins)

Every official Manosaba Cut-In (`ema_002/003`, `hiro_001/003`) transforms a character's Daily Standing Sprite along **four invariant mathematical laws**:

1. **Spotlight Notan Pyramid & Hollow Midtones (`Mid[0.3–0.7] < 22%`)**
   - **`SpotlightRatio (HeadY / LowerHalfY) ≥ 2.1×`** (official: Ema `2.56×`, Hiro `2.50×`, Hanna `v9.4B` `2.22×`).
   - **`MidtoneShare (V ∈ [0.3, 0.7]) ≈ 19%–24%`** (official: Ema `19.7%`, Hiro `18.9%` vs daytime sprites `33%+`): Ruthlessly collapse cluttered medium-grey 3D folds into crisp **Dark planes (`V ≤ 0.30`, 53%–73%)** vs **Spotlight Face/Crown (`V ≥ 0.70`)**.
   - **Hard Ban**: NEVER leave sunlit bare thighs or bright unshaded lower skirts brighter than the head.
2. **Inverted S–V Curve (Low-Sat Brights × High-Sat Darks)**
   - **Brightest highlights & face skin (`V > 0.85`)**: Stay **ultra-low saturation (`S ≈ 0.06–0.16`)** — spotless velvety porcelain.
   - **Deepest dark shadows & dark cloth (`V < 0.30`)**: **NEVER neutral grey-black!** Rise to **high chromatic saturation (`S ≈ 0.65–0.85`)** in the character's signature dark hue (Ema = deep indigo-violet `RGB(36,33,56)`; Hiro = deep crimson-burgundy `RGB(64,15,38)`; **Hanna = deep forest-emerald velvet**; Sherry = deep midnight indigo).
3. **1–2 Hue Convergence + Global Signature Surface Veil**
   - Official 2D `S–V` scatter plots collapse into **1–2 narrow hue ribbons** (Ema: pink-violet + cool indigo; Hiro: pure crimson). **Ban 5-hue multicolor realism!**
   - **Global Signature Surface Veil**: Wash white cloth, black cloth, and shadow edges in a unified light character-theme veil (Ema's white shirt is lilac-pink `RGB(199,167,202)`; Hiro's white collar is blush-pink `RGB(224,175,200)`).
   - **Green-Character Safety Rule (Hanna)**: Strictly eliminate stray cold steel/cobalt blue (`Hue 170°–275°`) from white lace & bottom white roses! Keep white lace clearly readable as **crisp ivory-sage white (`S ≤ 0.14–0.16`)** (never green cabbage), let dark velvet & lower roses carry rich deep forest-emerald chroma, and keep skin healthy velvety porcelain (never sickly green!).
   - **Blue-Character Anti-Ema-Pink Safety Rule (Sherry)**: Conditioning Phase 3 on official pink/crimson masters (`ema_003 + hiro_003`) leaks **Ema's bubblegum-pink hair tips, silver-bleached bangs, muddy warm-brown cloak highlights, and pink-lilac white cloth shadows (`R - G ≈ +11`)** onto blue-haired characters! Always audit against the character's official standing sprite (`sherry_01_normal`) and stained glass (`sherry_glass_001`), strictly eradicating stray hair-tip pink/violet (`Violet ≤ 1.1%`), restoring unmistakable **pure cerulean sky-blue hair + unified royal-cerulean Hair AO blocks**, shifting white cloth shadow veils from pink-lilac back to **crisp icy-cerulean (`B > G ≥ R`, `B - R ≈ +14–+18`)**, and sinking lifted grey-indigo darks (`Dk1`) down into **deep high-saturation midnight-sapphire velvet (`Dk0 [0–0.15] ≈ 33%–36%`, `S ≈ 0.74`)** while strictly protecting face skin, blush hatches, mouth, ear, hands, and warm bronze/tan trims!
4. **Broad Flat Color-Block Consolidation (`FlatInterior ≈ 54%–67%`) & Native Chiaroscuro**
   - Absorb secondary ruffle/petal/skirt folds into calm flat shadow planes rather than shading every micro-fold in 3D.
   - Paint Cut-In chiaroscuro **NATIVELY** via soft-blueprint re-painting against Native-2K official masters — **NEVER** slap a heavy grey C# multiply vignette over a bright daytime standing sprite!

---

## 2. Native-2K Linework, Hair AO, Face Luminance, & 6-Step Minimalist Eye Grammar

### A. Textured Dry-Brush Charcoal Linework (Ban Smooth AI Vector Lines!)
- All eye contours, lashes, brows, hair tips, and garment edges MUST exhibit hand-drawn **rough dry-brush / charcoal grain**, organic pressure tapers, and broken/lost edges inside dark shadows — NEVER smooth uniform anti-aliased cel-anime outlines.
- **Hair Occlusion (AO) Signature Color-Blocks**: Instead of realistic muddy brown/grey hair shading, brush **clean flat graphic color-blocks of the character's signature color directly into recessed hair AO zones** (under bonnet/hat brim, behind neck/ears, inner twin-tail crevices):
  - Ema: bold neon-pink + cool cyan blocks; Hiro: bold pure crimson blocks; **Hanna: luminous emerald-lime / sage-olive blocks**; **Sherry: unified crisp royal-cerulean / deep cobalt-azure blocks (ZERO pink hair tips!)**.
- **Bangs**: 5–7 clean graphic locks with whisper-fine colored lines (NEVER heavy standing-sprite dark ink!), letting lower tips go **delicately semi-translucent** over the furrowed brows.

### B. Face Luminance Cap & Expression Grammar (`PureWhite < 2%` Law!)
- **Anti-Sticker-White Law**: Official Cut-In faces are **NEVER blown-out pure `#FFFFFF` white**!
  - Measured official `PureWhite(RGB ≥ 248)`: Ema `1.6%–2.0%`, Hiro `0.4%`, `P50 = 238–240`, `P90 = 245–248`, `Luma Mean = 226–234`.
  - Keep face skin in a **velvety, lightly tinted porcelain range (`Luma Mean ≈ 220–234`, `P90 ≤ 245`, `PureWhite < 2%`)** with `SkinWarmth (R-B) ∈ [13, 21]` and a **clean broad translucent bangs cast shadow across the upper forehead & brow ridge**.
- **Cheeks & Mouth**: Soft warm-rose airbrush mist blush directly beneath the eyes accented by delicate light diagonal hand-drawn blush hatches (like `ema_003`), slimmer gothic V-chin with whisper-thin colored contour, and an **outline-free (or whisper-soft dusty-rose edged) luminous coral-salmon shouting mouth** (`#E87E8C` → `#F9B2BC` tongue + tiny crisp white canine corner).

### C. The Definitive Ema-2K-Measured 6-Step Minimalist Eye Grammar (Zero-Regression!)
Diffusion models carry overwhelming mainstream-anime priors (stark `#FFFFFF` sclera, sharp cat-eye eyeliner wings, glossy white specular halo rings, dark marble pupils). Lock AI strictly for dry-brush lashes/face, then enforce these exact **6 measured steps** (`ema_003` pixel-verified):

1. **Serrated Dark-Charcoal Upper Lashes + Crevice-Only Occlusion Wedge**:
   - Keep upper eyelash main bar **dark charcoal-umber** with jagged short lash teeth poking down into the upper iris shadow.
   - Brush a **vivid signature-color occlusion wedge** **STRICTLY inside the narrow crevice where the upper eyelash ridge meets overlapping bangs** (Ema: `#D6143E` magenta-red; Hiro: `#E01424` crimson; **Hanna: vivid emerald-lime `#3AC446`**; **Sherry: crisp royal-cerulean `#1976E8`** where blue bangs cross the upper charcoal lash) — NEVER dye the whole lash or eyebrow like colored eyeliner! **BAN** parallel cel double-eyelid arcs hovering above the lash.
   - **Tilted 3/4 Head Upward Lash Scanner**: On strongly tilted heads (e.g., Sherry's ~32° tilted-up 3/4 head, `ang = -0.45`), always measure calibrated `(cx, cy, rx, ry)` on a 32px zoom grid and scan **UPWARDS from iris interior** requiring a **2px contiguous dark charcoal lash bar (`l < 0.22`)** so hovering eyelid creases or tiny interior specular flecks NEVER trigger false lash boundaries on wide-open OR half-lidded poses!
2. **Clean Unpainted Flesh-Toned Sclera (Zero Stark White & Zero Grey Smudge!)**:
   - Define the sclera loosely WITHOUT painting stark `#FFFFFF` fill AND WITHOUT painting muddy grey shadows — keep it nearly identical to clean surrounding face flesh (`Ema: #FFEBF0` vs cheek `#FFEFF7`).
3. **Restrained, Open Eye Corners**:
   - Trim/soften protruding sharp black cat-eye outer eyeliner spikes and heavy inner corners so the eye silhouette stays open, clear, and expressive.
4. **Real Studio-Artist Rough Dry-Brush Eyeball Contour (`E1` Transplant — BAN Procedural C# Rings & Sand-Dots!)**:
   - Omit closed black lower-eyelid lines! **NEVER** synthesize eyeball contours with procedural C# circles (`smooth vector wire ring`) OR isotropic 2D `Fbm` stipple noise (`pixelated spray dots`) — both look artificial at 2K!
   - Instead, **extract the REAL studio-artist rough dry-brush eyeball contour alpha & relative darkness map directly from unpacked Native-2K `RefuteCutIn_Ema_003.png`** (`Eye A: cx=869.5, cy=473.5, rx=35.5, ry=28.5, tilt=+11°`, preserving Ema's authentic bold rough right flank, slimmer sketchy left flank, and faint incomplete open bottom gaps!), hue-translate strictly to the target character's saturated colored contour pigment (Hanna: deep forest-emerald flanks → vibrant light broken emerald bottom; Sherry: deep warm umber-amber flanks → broken honey-gold bottom), and warp bilinearly onto both eyes (mirrored for inner/outer symmetry, `templateR=89.5` so zero gap forms along the iris edge).
5. **Airy High-Value Pastel Base + Cool Hue-Shifted Upper-Hemisphere Shadow (`冷色移球面顶影`, ZERO Decorative Clutter!)**:
   - Brush ONE clean watercolor base wash at **high Value & medium-low Saturation (`V ≈ 0.96–1.00, S ≈ 0.42–0.46`)**.
   - Wrap the upper hemisphere (`sphY = ey - 0.22·ex²`) with a broad, smooth, **cool hue-shifted shadow (`V ≈ 0.60–0.76, S ≈ 0.34–0.38`)** — **NEVER plain neutral grey!** Shift the upper shadow **60°–115° toward cool blue** relative to the warm iris base to create jewel-like chromatic depth:
     - **Ema**: Warm Pink (`345°`) → Cool Blue-Violet (`285°`)
     - **Hanna**: Warm Chartreuse-Emerald (`94°`) → **Cool Dusky Slate-Blue (`210°`, locked `v9.4B`)** or Teal-Blue (`184°`)
     - **Sherry**: Warm Amber-Gold (`42°`) → Cool Dusty Slate-Indigo/Teal (`205°–230°`)
   - **HARD BAN**: ZERO decorative sparkles, ZERO radial crystal facets, ZERO neon-yellow lower crescents, ZERO glossy multi-ring reflections!
6. **Floating High-Value × High-Saturation Soft Watercolor Oval Pupil (ZERO Black, ZERO Dark Hard Button!)**:
   - Paint ONE soft watercolor-feathered vertical oval slightly upper-center straddling the cool-top/pastel-bottom boundary, keeping **HIGH Value (`V ≈ 0.92–1.00`)** while jumping cleanly in **Saturation (`S ≈ 0.68–0.74`)** (`Ema #FF5190` → **luminous pure emerald `H=118°`** for Hanna), with only a feather-soft slightly richer perimeter kiss — **ZERO pitch-black dot, ZERO dark hard bullseye ring, ZERO bright white halo ring!** *(Hiro-style alternate: razor-thin dark vertical slit when a character specifically requires cold prosecutor intensity.)*

### D. The 5 Regional Coloring, Colored-Ink & Seam-Transition Laws (Proven on Native-2K 5-Zone Anatomy)
Macro Notan and eye grammar alone still leave a subtle "outlined anime illustration" seam feel unless all five regional transition laws measured on Native-2K `ema_003` & `hiro_003` are honored:

1. **Zone-Graded Colored Linework & Lower-Body Lineart Dissolution (`分区彩线 ＋ 下半身融线定律`)**:
   - Official Cut-Ins are **painterly dissolved-edge watercolors**, NEVER uniform black manga lineart!
   - **Head / Upper Body**: Keep ink light and richly chromatic (`Head Ink% ≈ 8%–11%`, `Ink V ≈ 0.30–0.32`, `ColoredInk(S≥0.35, V≥0.18) ≥ 45%`, `PitchBlackInk(V<0.14) ≤ 34%`): plum/magenta on Ema (`H=335°`), crimson-wine on Hiro (`H=346°`), warm olive-sepia on Hanna (`H=55°–75°`), royal-cobalt/plum-indigo on Sherry (`H=222°–245°`).
   - **Below the Waist (Skirt / Lace / Roses / Legs)**: **Dissolve dark outlines dramatically (`LowerInk% ≤ 5%`, `AvgGrad ≤ 0.025–0.035`)!** Official `Hiro_003` drops to `0.8%` skirt ink (`AvgGrad=0.011`) and `Ema_003` drops to `5.0%` (`AvgGrad=0.022`) — adjacent dark shapes meet via soft color-block value/chroma edges, NOT black wire borders around every pleat, ruffle, or bottom rose petal!
2. **Atmospheric Airbrush Hair Cloud & Translucent Skin-Bleed Bang Tips (`头发柔焦云 ＋ 刘海尖端透肤`)**:
   - Treat hair masses as calm airbrushed atmospheric clouds (flat smooth 1D `V` plateaus, `Head AvgGrad ≈ 0.05–0.08`) rather than slicing every hair strand between twin dark outlines (`AvgGrad ≥ 0.20`).
   - **Bang-Tip Translucency**: Even Hiro's jet-black bangs turn warm translucent skin-tinted grey-rose (`#8B5E6B → #D9A7B5`) along the bottom `14–22 px` overlapping forehead skin — softly bleed warm forehead skin into lower bang tips (strictly excluding upper charcoal lashes!).
   - **Hat/Bonnet-to-Hair Seam**: Use a broad `18–30 px` feathered cool/theme cast shadow with **ZERO hard black dividing wire**.
3. **Shared Twilight Hue-Bridge Across Hands/Skin & Adjacent White Cloth (`手影＝袖影同色相桥接`)**:
   - Foreground hands & fingers use ultra-fine broken colored ink (`V ≈ 0.24–0.32`, never thick black knuckles).
   - Palm/finger shadows MUST share the **exact same atmospheric twilight hue** (Ema: lilac-rose; Hiro: burgundy-rose; Hanna: warm sage-umber; Sherry: cool lavender-periwinkle) as the adjacent white cuff/sleeve shadows so skin and fabric inhabit one unified light field instead of clashing warm-vs-cold across a thick black line.
4. **Calm 2-Plane Flat White Cloth (`Mid ≈ 15%–18%`) & Silky Velvet Dark Coat**:
   - Render white collars, bows, cuffs, and lace blouses in **calm 2-plane flat wash** (luminous veil-tinted highlight + one flat broad shadow plane, `AvgGrad ≈ 0.044–0.077`) — avoid busy 3-tier cel ripples or heavy black outlining on every ruffle scallop.
   - Render dark coats/capes as silky velvet (`V ≈ 0.05–0.14`) sculpted by 1–2 soft airbrush theme-color sheen ribbons plus crisp ultra-fine bright piping.
5. **Global Top-to-Bottom Cool/Theme Atmospheric Veil + Bottom-Up Ambient Bounce (`全局纵轴蒙层 ＋ 底缘环境反光`)**:
   - Apply one **continuous top-to-bottom atmospheric veil** starting softly from the upper chest down through the waist, skirt, and legs — **BAN abrupt brightness cliffs at the waist** (e.g., bright Band 4–5 white lace snapping straight into dead-dark Band 6 skirt!).
   - **Tartan / Pattern Dissolution + Hem Bounce**: Swallow upper/mid plaid skirts, dark lace, and lower florals under a unified high-saturation dark velvet veil, then let luminous theme-color + subtle warm-accent **bottom-up ambient bounce** glow gently along the lower hem / inner-knee rim (`Hiro Band 7–8 MeanS = 0.86–0.87`, `Ema Bare Thighs = cool periwinkle-slate RGB(124,127,173)` + warm inner-knee kiss).
   - **Silky Watercolor Interior Grain**: Keep flat interior micro-roughness smooth (`PaperGrain ≈ 0.0023–0.0035` vs noisy `0.0065+` upscaled AI grain) via edge-preserving flat-interior smoothing that never blurs eyes, lashes, or crisp jewelry highlights.

### E. The 3 Macro Style-Perception Laws (0.3-Second First-Glance Cohesion, Proven in Stage 24–25)
First-order pixel histograms can pass while a portrait still feels subtly "different artist" at 140px popup distance unless these 3 spatial perception laws (audited by `scripts/audit-style-perception.ps1`) are satisfied:

1. **Mirrored Diagonal Dramatic Key×Shadow Lighting (`DirAngle ≈ 90° ± 25°`, BAN Pure Vertical Flat Light!)**:
   - Official `Ema_003` (`115.0°`, Upper-Right Lit → Lower-Left Dark Coat Wedge) and Official `Hiro_003` (`64.1°`, Upper-Left Lit → Lower-Right Dark Skirt Wedge) are exact mirror opposites (`90° ± 25.5°`), NOT uniform top-to-bottom dimming (`88°–90°`)!
   - Always sculpt a cohesive **diagonal shadow wedge** that simultaneously establishes 3D side-light volume AND absorbs shadow-side secondary details (e.g. Hanna's right twin-tails, right waist lace, hip rose, and right skirt roses; Sherry's left cloak wing and lower-left plaid flank) into ONE calm velvet rest mass (`Top3Rest ≥ 60%–75%`, `Shapes ≤ 22–28`), paired with a subtle lit-side rim kiss (`Hiro`-style left skirt rim / `Ema`-style right bare-thigh atmospheric sheen).
2. **Lost-and-Found Edge Hierarchy (`FocusHard% / SecHard% ≥ 3.0×`)**:
   - Official Cut-Ins concentrate sharp drawn ink strictly inside the focal zone (face, eyes, foreground hand/prop) while dissolving `74%–86%` of secondary body transitions into wide, borderless soft watercolor washes (`Ema = 2.9–3.3×`, `Hiro = 4.4–8.1×`).
   - **Rule for New Characters**: Paint secondary hair locks, ruffles, and lower garments with wide borderless soft brushwork natively in Phase 3 instead of enclosing every ornament in closed manga wireframes.
3. **Gothic Translucent Cool Forehead Brow Shadow (`ForeheadDrop ≈ 25–35`) & Clean Cheek Frame**:
   - Official `Ema_003` casts a bold cool lilac-slate translucent shadow (`ForeheadDrop = 35.6`) beneath the bangs across the brow ridge while keeping mid-cheeks bright velvety porcelain — creating haunting gothic depth without muddying skin!
   - Always weight brow-ridge shadows onto **forehead skin & lower bang tips (`skinBias`, strictly outside `eyeTightProt` irises/lashes)** so pale blond/blue crown bangs stay luminous; mute overly loud high-saturation accessories crowding right beside the temples.

---

## 3. Proven End-to-End `v10` Production Pipeline (Validated on Hanna Counter `v9.4B`)

### Phase 1: Pure ~3.5-Head Dual-Pose Anatomy + 3-Tier Diagonal Notan Block-In (Before Any Coloring!)
1. Lock minimalist monochrome **~3.5-head petite gothic-doll dual-pose sketches** (ultra-narrow shoulders `≈ 0.85–1.0×` head width, whole-body coherent **3/4 side-turn `侧身`** where head, chest centerline shifted to ~1/3, far receded shoulder, waist, and sweeping skirt rotate together!) **AND block in a 3-tier diagonal Notan light-and-shadow map (`90° ± 25°` mirrored to facing direction)** right at the sketch stage so big calm shadow masses are designed from stroke 1!
2. Never patch broken frontal torsos piece-by-piece (causes Frankenstein patchwork). Get user approval on pure anatomy FIRST.
3. Convert approved sketches to blurred (`r=2px`) **faint-indigo dark-stage ghost underdrawings** on `#0B1024` (eliminates hard cel-trace lock!).

### Phase 2: Canonical Costume & Hands Lock (Unobstructed Pose First!)
1. Always start with the **unobstructed pose** (e.g., Hanna Counter before fan-veiling Dodge) via the **3-Anchor Setup**:
   - Image 1: Official Cut-In Master (`ema_003 + hiro_003`)
   - Image 2: Faint-indigo Ghost Underdrawing
   - Image 3: Official Character Face/Costume/Prop Reference Card (cropped directly from the game's real standing sprite so zero canonical landmarks are forgotten!)
2. If tiny hands (`~45px`) blur, refine ONLY each hand via a localized `260–310px → 1024` high-density tile (`dx=0, dy=0` seamless merge).

### Phase 3: Native Full-Body Cut-In Translation (Eliminate Standing-Sprite Cel Contamination!)
1. Pre-align any accidental stray hue pollution (e.g., cold blue → emerald-gold on Hanna), then apply a **`r=2px` soft blur** across the costume-locked 1024 canvas to completely dissolve smooth cel-anime vector lines.
2. Re-paint the full character natively against **ONLY Native-2K Official `ema_003 + hiro_003`** (or `ema_002 + hiro_001` for Dodge — **ZERO daytime standing sprites in `ImagePaths`!**), explicitly prompting all **5 Regional Transition Laws (Section 2D)** UP FRONT at native generation time: **airy low-ink hair clouds (`Head Ink% ~10%`) with translucent skin-bleed bang tips, calm 2-plane flat white cloth/ruffles (ban busy 3-tier cel ripples!), fine colored finger ink bridged to cuff shadow hue, and dissolved below-waist skirt/lace outlines (`LowerInk% <= 5%`) under a continuous top-to-bottom twilight veil**. *(Structural line density & 2-plane cloth simplification are far cleaner when painted natively in Phase 3 than patched post-lock!)*
3. Result: authentic dry-brush charcoal linework, calm flat velvety dark shadow planes, hollow midtones (`~24%`), hair AO signature color-blocks, and preserved hands/costume natively without any muddy C# dimming filter!

### Phase 4: Native-2K Dry-Brush Face/Lash Tile + Deterministic 6-Step Eye Finish
1. Crop a tight `270×270 → 1024` face+eyes tile from the Phase 3 native master and softly blur (`r=6px`) **strictly the two eye sockets** (erasing smooth cel eye lines while locking bonnet/hair/mouth).
2. Re-paint against **Native-2K `official_2k_eyes_lashes_master.png`** (`ema_002/003` + `hiro_003` close-ups) to nail rough dry-brush serrated lashes, crevice-only signature occlusion wedges, cheek hatches, and face depth.
3. Apply the **zero-regression deterministic 6-Step Minimalist Eye Finish** (Section 2C: locked pastel base + cool blue-shifted spherical upper shadow + floating high-V/high-S soft oval pupil + **`E1` real Native-2K `ema_003` studio-artist contour transplant**, plus pixel-level upper-lash protection for half-lidded poses!) + gentle face peak cap (`PureWhite < 2%`, `P50 ≈ 229–238`) → merge seamlessly at `dx=0, dy=0`!

### Phase 5: Same-Character Paired-Pose Differential (同源差分法) + Mandatory 2K Lash Upgrade
- Derive the paired pose (e.g. **Hanna Normal Dodge** from locked **Hanna Counter**) using:
  - Image 1: Locked Counter native Cut-In master (locks 100% identical face, bonnet, hair AO, dry-brush linework, 2-hue dress, and lighting);
  - Image 2: Pixel-aligned Dodge faint-indigo ghost underdrawing (locks Dodge arms/prop geometry);
  - Image 3: Official Native-2K Dodge Master (`ema_002 + hiro_001`, locks aloof Dodge expression).
- **Mandatory Paired-Pose 2K Face/Lash Tile Upgrade**: Never leave the paired differential pose with blurry `270px`-upscaled lashes! Crop `(210, 115, 270×270) → 1024`, apply a localized `r=4px` blur strictly over the two eye sockets, and run ONE Native-2K dry-brush face/lashes upgrade pass against `official_2k_eyes_lashes_master.png` + the character's locked Counter 2K face tile before applying the exact same **`E1`** 6-Step Eye Finish (with pixel-level half-lidded lash protection) and synchronizing **exact shared union crop bounds** (`0 px` drift between poses!).
- **Spatial Pixel-Lock Bypass for Prop Refinements**: Whenever a local edit must close or open a physical distance between two anchored landmarks (e.g. pulling a fan closer to a hand to build a compact solid base instead of an awkward long handle), pure text-guided edits hit pixel lock. Physically shift/re-block the prop onto a rough composite blueprint tile FIRST, then run ONE seamless dry-brush repaint pass!

### Phase 5B: Non-Destructive Tier 1 Regional Transition Polish vs Tier 2 Surgical Micro-Tile
When a locked portrait already nails pose, anatomy, costume, and `E1` eyes, refine regional coloring & seam cohesion **WITHOUT re-rolling or risking face/hand identity**:

1. **Tier 1 — Deterministic Pixel-Locked Regional Transition Finishing (Default First Pass, Zero Identity/Costume/Alpha Drift)**:
   - **Strict Alpha & Dual-Mask Safety (Empirically Proven in `v11.1`)**: Preserve the locked portrait's verified hole-free Alpha channel **1:1 (`AlphaDiff = 0 px`)** and calibrate **TWO separate masks** on a pixel grid:
     - `eyeTightProt`: Tightly wraps ONLY the two `E1` irises + dark serrated upper eyelash bars — used exclusively by **Pass 3 (Bang-Tip Translucency)** so lower bang tips hovering immediately above lashes/brows are NOT blocked from bleeding translucent warm forehead skin!
     - `landmarkProt`: Adds brows, mouth/smirk, bronze gems, wing pins, pigeon/prop focal details, and warm accent florals — protects crisp details during ink/veil passes.
   - **5-Pass Regional Execution (With `v11.1` Anti-Drift Guards)**:
     1. *Surface-Gated Colored Ink & Below-Waist Dissolution*: Gate bright colored-ink V-lifting (`minV = 0.24–0.30`) strictly by **adjacent surface luminance (`maxNb >= 0.45`)** so ink on bright skin/hair/white-cloth/hands turns luminous chromatic pen while deep dark-cloth crevices remain grounded in velvety gothic darks (**preserving Official `PitchBlackInk ≈ 20%–33%`** — NEVER lift all darks globally to `12%` milky fade!). Apply subtle ink thinning (`28%–34%`) on thick finger/white-sleeve strokes, and below waist dissolve dark interior pleats/petticoat/rose lines (`60%–64%`) into local high-saturation velvet surround;
     2. *Translucent Skin-Bleed Bang Tips*: Using `eyeTightProt` (never the broad brow mask!), search `18–20 px` along the head tilt axis from non-skin hair/bang-ink pixels to forehead skin and blend `~50%` warm blush-porcelain skin translucency into the lowest bang tips;
     3. *Hand-to-Cuff Twilight Hue Bridge*: Extend skin-shadow bridging up to `V ∈ [0.36, 0.90]` on shadowed palm/knuckle/wrist bands so warm pink skin shadows smoothly match adjacent cool icy-blue or ivory-sage cuffs;
     4. *Continuous Top-to-Bottom Atmospheric Veil & Bottom-Up Ambient Bounce*: Smooth out waist brightness cliffs via a gentle downward twilight multiply ramp + local contrast calm (`r=5`), then bloom luminous bottom-hem chroma (`B8 Sat → 0.80+`) + whisper-warm inner-knee rim kiss. **Green-Character White-Lace Desaturation Guard (`v11.1`)**: On green-themed characters (`Hanna`), NEVER apply a strongly green-biased multiply (`ΔG ≥ +0.08`) to waist white lace — it turns white lace into mint-cabbage green! Use a **near-neutral twilight sage multiply (`ΔG ≤ +0.03`) + explicit white-lace saturation cap (`S ≤ 0.15` in `H ∈ [90°, 175°]`)** so shadowed lace stays unmistakably crisp ivory-sage WHITE;
     5. *Flat-Interior Edge-Preserving Bilateral Polish*: Apply small-radius (`r=2, σ_s=1.5, σ_r=0.065`) bilateral smoothing strictly inside low-gradient flat surfaces (`PaperGrain` halved toward `~0.0034–0.0038`) without softening eyes, lashes, or jewelry.
2. **Tier 2 — Surgical Localized Micro-Tile (`320×320 → 1024`) — Empirical Decision Boundary (`v11.1`)**:
   - **Physical Ceiling of Tier 1**: Deterministic pixel passes cleanly solve below-waist dissolution (`-53% to -55%` skirt ink), plaid velvet veiling, bang-tip translucency, hand×cuff hue bridging, paper grain (`-42% to -48%`), and waist brightness cliffs (`Hanna HeadBright 65.9% → 78.4%`), **but cannot redraw underlying 3-tier cel ruffle silhouette geometry or reduce dense multi-strand hair-lock counts (`Head Ink%` drops only ~1–1.5% geometrically)**.
   - **Why Tier 2 Is Gated & Usually Rejected on Locked Dual-Pose Assets (Proven by Stage 22 Blind A/B on Hanna Waist Lace)**: Controlled `320×320 → 1024` tile repainting simplified lace folds into softer 2-plane strokes, **but simultaneously erased canonical scalloped lace hem loops (breaking Counter↔Dodge twin continuity!) and rebounded waist white brightness back into a Notan cliff**.
   - **Rule**: Only attempt Tier 2 if a severe structural flaw blocks acceptance AND judge strictly in **400% blind A/B + Counter↔Dodge continuity check**; discard immediately if ANY canonical landmark or Notan balance regresses. For brand-new characters, bake calm 2-plane white cloth & airy hair clouds directly into **Phase 3** instead!

### Phase 6: Clean Alpha, Pure-White Defringe, & Mandatory Verification Gates
1. Extract `#0B1024` dark-stage Alpha using **tight outer 4-border BFS + strictly bounded exterior enclosed-loop seeds (e.g., raised arm crooks) + 1px dark-ink lower-stocking barrier** (never interior flood-fill into dark skirts/cloaks!) + `C¹` smooth bottom fade + outer dark-bloom defringe tested on **pure `#FFFFFF`** (simulating the `t=0.45s/1.33s` white Cut-In flash!).
   - **Deep-Velvet Dark-Character Hole-Free Alpha Transfer Law (Sherry `V2` Proven)**: When remastering a dark midnight-indigo/sapphire character's shadow floor down into authentic `Dk0 [0–0.15]` velvet, darkened cloak pixels will collide with the `#0B1024` background RGB tolerance if BFS runs afterward! Always extract the verified hole-free Alpha mask **BEFORE** velvet shadow deepening (from the lifted `V1` master) and **transfer that exact Alpha channel 1:1 onto the color-block remastered `V2` RGB**!
2. **Official-Spec Zero-Plateau Optical Rim Glow (`*_lum.png`) & Crisp Drop Shadow (`*_shadow.png`) + Perceptually Balanced `LumTint` (`v12.1` Mandatory!)**:
   - **Root Truth Measured on Unpacked Unity 6 Assets & Official `CutIN_Ema2`**: Official `ema_003.png` / `hiro_003.png` do **NOT** bake an outer neon halo onto the portrait PNG itself; the atmospheric character-colored aura is rendered by **Layer 2 (`*_lum.png`, SortingOrder `-100`)** while the sharp graphic drop shadow over the stained glass is rendered by **Layer 4 (`*_shadow.png`, SortingOrder `290`)** (`ShadowTint = (0.451, 0.490, 0.600)`, `alpha ≈ 0.50`).
   - **Hard Ban on Morphological Dilation Plateaus (`dilate=5`) & Raw sRGB→Alpha Inflation (`v12.1`)**: Unpacked `RefuteCutIn_*_luminescence` assets are **RGB24 sRGB (`ColorSpace=1`)** textures that URP hardware gamma-decodes ($x^{2.2}$) on sample; copying sRGB brightness directly into linear PNG Alpha inflates feather pixels by $x^{1/2.2}$ (2.3×), and adding `dilate=5` + `gain=1.15` creates an opaque `9 px` neon sticker band that clogs delicate ribbons/hair cutouts over bright gameplay boards (especially on high-luma green tints like `#B3FF61`, Rec.709 $Y = 0.89$). Always derive BOTH layers via **`scripts/build-lum-shadow.ps1`** whenever a foreground portrait is created or updated:
     - **`*_lum.png`**: `512px` height (`contentH = 472, pad = 20`, runtime `lumScale = 512 / 472 = 1.0847×`), **zero morphological dilation + dual-band Gaussian (`σ_tight = 2.0, σ_wide = 5.2, w_tight = 0.52`) with smooth power shoulder (`gain = 1.85, gamma = 1.38`)** → **`0 px` hard plateau**, aligned to official `CutIN_Ema2` smooth optical decay; pair with runtime `CharLum` peak `0.55f` and perceptually balanced `LumTint` (`Ema: #F2AEEE`, `Hiro: #F87076`, `Hanna: #A2D46C`, `Sherry: #6EB6F2`).
     - **`*_shadow.png`**: `512px` height (`contentH = 504, pad = 4`, runtime `shadowScale = 512 / 504 = 1.0159×`), **zero dilation + 1px anti-aliased crisp silhouette (`blur = 1, passes = 1, gain = 1.12`)** → **`MeanA ≈ 235–244`** (matching Official `ema_shadow = 228` / `hiro_shadow = 238`).
3. Run **ALL 4 Verification Gates**:
   - **Automated Style Gate** (`scripts/audit-cutin-style.ps1`): `Spot ≥ 1.90×` (target `2.1–2.6×`), `SkinWarmth R-B ∈ [12, 21.5]`, `MidtoneShare ≤ 26%`, `HeadBrightShare ≥ 75%` (noting chest-height white props like Hanna's fan).
   - **Face Luminance Gate**: `PureWhite(RGB ≥ 248) < 2%`, `Luma Mean ≈ 220–235`.
   - **2K Eye & 4-Row HSV Scatter Visual Proof**: Direct side-by-side beside Native-2K `ema_003` & `hiro_003` (verify zero stray hue clouds, clean flesh sclera, cool hue-shifted spherical upper shadow, floating high-V/high-S pupil).
   - **10-Layer Cut-In Parity + 55-Frame 25fps GIF**: Verify visual cohesion inside the character's actual shattering stained glass!

```powershell
# 1) Apply zero-drift Tier 1 regional coloring & seam transition polish
#    Profiles: HannaCounter | HannaDodge | SherryCounter | SherryDodge
& ".\.agents\skills\manosaba-cutin-style\scripts\polish-regional-seams.ps1" `
  -PortraitPath "docs\references\manosaba\portraits\sherry\sherry_003_counter.png" `
  -OutPath "<output-dir>\sherry_003_counter.png" `
  -Profile SherryCounter

# 2) Apply mirrored diagonal dramatic lighting (90+/-25 deg), shadow-side consolidation & cool brow cast shadow
& ".\.agents\skills\manosaba-cutin-style\scripts\sculpt-diagonal-lighting.ps1" `
  -PortraitPath "<output-dir>\sherry_003_counter.png" `
  -OutPath "<output-dir>\sherry_003_counter_v12.png" `
  -Profile SherryCounter -RebuildLumShadow

# 3) Regenerate official-spec tight contour halo (*_lum.png) & crisp drop shadow (*_shadow.png)
& ".\.agents\skills\manosaba-cutin-style\scripts\build-lum-shadow.ps1" `
  -Directory "docs\references\manosaba\portraits\sherry"

# 4) Run automated Notan, HSV Color-Block & Regional Seam Style Gate + 3-in-1 Perception Diagnostic Board
& ".\.agents\skills\manosaba-cutin-style\scripts\audit-cutin-style.ps1" `
  -CandidatePath "<path-to-candidate.png>" `
  -OfficialEmaPath "<path-to-ema_003.png>" `
  -OfficialHiroPath "<path-to-hiro_003.png>"
& ".\.agents\skills\manosaba-cutin-style\scripts\audit-style-perception.ps1" `
  -CandidatePath "<path-to-candidate.png>" -CandidateName "Candidate" `
  -EyeLX 546 -EyeLY 158 -EyeRX 613 -EyeRY 190 `
  -OfficialEmaPath "<path-to-ema_003.png>" -OfficialHiroPath "<path-to-hiro_003.png>" `
  -OutBoardPath "<path-to-3in1-board.png>"
```

---

## 4. Concise Evolution History (Key Lessons Learned)

- **`v1–v3` (Stage 4–5.1)**: Established paired `Daily → Cut-In` Notan laws, Probe A/B/C falsification (no cel-raster conditioning), and verified outer-4-border dark-stage matting.
- **`v4–v5` (Stage 5.2–7)**: Proved 3D yaw vs 2D roll, coherent whole-body 3/4 side-turn torso, soft background-erase pixel-lock bypass, and same-character differential continuity.
- **`v6–v7` (Stage 9–10)**: Discovered Anatomy-First faint-indigo ghost underdrawing, 3-Anchor canonical costume fidelity (never simplify outfits into generic black dresses), high-density localized hand tiles (`dx=0, dy=0`), and banned muddy grey C# dimming filters.
- **`v8` (HSV Color-Block Science)**: Quantitatively proved the 4 Color-Block Laws (`Hollow Midtones ~19%`, `Inverted High-Sat Darks S=0.76–0.80`, `1–2 Hue Convergence`, `FlatInterior 54%–67%`), Hair AO signature color-blocks, and Global Signature Surface Veil.
- **`v9–v9.4B` (Native-2K Eye Forensics → Hanna Counter Breakthrough)**: Discovered from unpacked 2K textures (`1472×2048` / `1556×2048`) that official Cut-Ins use rough dry-brush ink, serrated charcoal lashes with crevice-only signature occlusion wedges, velvety non-blown-out faces (`PureWhite < 2%`), and the **Ema-2K 6-Step Minimalist Eye Formula** featuring **clean flesh sclera + cool blue hue-shifted upper-hemisphere shadow + floating high-V × high-S soft oval pupil**.
- **`v10–v10.1` (`E1` Real Studio-Artist Eye Contour Transplant + Hanna Dual-Pose Final Lock)**: Proved Phase 5 Same-Character Paired-Pose Differential in one shot (`0 px` shared `768×917` bbox parity between Hanna Counter & Normal Dodge); eliminated both procedural stipple-dots and sterile smooth vector eye outlines permanently via **`E1` real Native-2K `ema_003` studio-artist contour extraction & hue translation** + mandatory **Native-2K lash tile upgrade** on the paired Dodge pose; and solved spatial pixel-lock on prop proportions via physical blueprint pre-shifting (locking Hanna's canonical compact smooth unribbed fan base + stout broad trapezoidal handle tail).
- **`v10.2` (Sherry V4-H1 Dual-Pose Final Lock + Blue-Character Color-Block Remaster & Hole-Free Alpha Transfer)**: Completed Sherry Counter & Normal Dodge (`886×887` shared `0 px`-drift bbox) with `E1` amber-gold × cool slate-indigo (`H=230°`) eyes on ~32° tilted-up 3/4 head (`ang=-0.45`, 2px contiguous upward lash scanner); proved the **Blue-Character Anti-Ema-Pink Safety Rule** (removing Ema-leaked pink hair tips & pink-lilac cloth veils back to official cerulean hair/AO + icy-cerulean white cloth veil + `Dk0 = 33%–36%` sapphire velvet floor + `Mid = 21%–22%`); and established **1:1 Hole-Free Alpha Transfer** so deep midnight-sapphire velvet darks never leak during `#0B1024` matte extraction.
- **`v10.3` (Official-Spec Tight Contour Halo `*_lum.png` & Crisp Graphic `*_shadow.png` + Reusable CLI `scripts/build-lum-shadow.ps1`)**: Reverse-engineered unpacked `ema_lum`/`hiro_lum` (`MeanA = 227–238`, `2–7px` tight edge) and `ema_shadow`/`hiro_shadow` (`MeanA = 228–238`, `3px` hard cutout), replacing legacy `30px`-fog `lum` blurs (`MeanA = 172`) with morphological disk dilation (`dilate=5px`) + crisp feather (`blur=2, passes=2`) and `1px` crisp drop shadow (`blur=1, passes=1`) + vivid high-chroma `LumTint` (`Hanna: #B3FF61`, `Sherry: #61C2FF`), packaged as reusable `scripts/build-lum-shadow.ps1` for all future portrait updates.
- **`v11.0` (Native-2K 5-Zone Regional Coloring, Colored-Ink & Seam-Transition Laws + Automated Seam Audit Gates)**: Dissected unpacked Native-2K `ema_003` & `hiro_003` across 5 anatomical zones + 400% micro-seams + 1D boundary transects + 8-band vertical veil profiles; proved the **5 Regional Coloring & Seam-Transition Laws** (zone-graded colored ink `46%–58%` + below-waist lineart dissolution `≤5%`, translucent skin-bleed bang tips, shared hand×cuff twilight hue bridge, calm 2-plane flat white cloth, continuous top-to-bottom veil + bottom ambient bounce + silky flat-interior paper grain), added Phase 5B (Tier 1 deterministic non-destructive seam finishing vs Tier 2 blind-A/B surgical tile rules), and extended `scripts/audit-cutin-style.ps1` with `ColoredInk%`, `PitchBlackInk%`, `LowerInk%`, `LowerGrad`, `PaperGrain`, and `WaistCliff` diagnostics.
- **`v11.1` (Stage 22 Dodge Polish Empirical Self-Review & Tier 1/Tier 2 Boundary Calibration)**: Validated Phase 5B end-to-end on both `hanna_002_dodge` & `sherry_002_dodge` (`0 px` Alpha drift, `Face PureWhite 0.00% / 0.57%`) through 2 self-reviewed Tier 1 iterations + a controlled `320×320 → 1024` Tier 2 lace tile A/B test; encoded 4 hard-won production fixes: (1) split `eyeTightProt` vs `landmarkProt` so bang-tip translucency actually fires right above lashes, (2) gate colored-ink V-lift by `maxNb >= 0.45` so gothic dark-cloth crevices retain official `PitchBlackInk ≈ 20%–28%` instead of over-lifting to `12%`, (3) enforce near-neutral twilight sage multiply (`ΔG ≤ +0.03`) + `S ≤ 0.15` cap on Hanna's white waist lace to prevent mint-cabbage color cast, and (4) proved via blind A/B that Tier 2 tile repainting on locked dual poses risks erasing canonical costume details (scalloped lace) and rebounding waist brightness — locking Tier 1 as the non-destructive post-lock default while folding Laws 1–5 natively into Phase 3 prompts for future characters.
- **`v11.2` (Route A Reusable CLI `scripts/polish-regional-seams.ps1` + Full 4-Portrait Counter & Dodge Parity Verification)**: Packaged the calibrated 5-pass Tier 1 regional seam polish (including enhanced upper-body bang-tip translucency, hair-interior softening, foreground pointing-hand plum-mauve ink thinning & twilight cuff hue bridge, plus `-RebuildLumShadow` integration) into reusable CLI `scripts/polish-regional-seams.ps1` covering all 4 calibrated profiles (`HannaCounter`, `HannaDodge`, `SherryCounter`, `SherryDodge`); verified all 4 poses end-to-end (`AlphaDiff = 0 px`, `Face PureWhite ≤ 1.16%`, `Sherry 7/7 PASS` on both poses, `Hanna HardEdge 23.3%→18.6% / 22.7%→17.6%`, `Z4 Skirt Ink ≤ 4.8%` across all 4, and full 2×4 10-layer parity alongside Official `Ema_002/003` & `Hiro_001/003`).
- **`v12.0` (3-in-1 Macro Style-Perception Diagnostics `audit-style-perception.ps1` + Mirrored Diagonal Key×Shadow & Brow Sculpting `sculpt-diagonal-lighting.ps1` — Full 28/28 ALL PASS!)**: Broke through first-order histogram Goodhart blindness via a 4-row perception board (Squint Notan & Light Direction Vector, Lost-and-Found Edge Heatmap, IPD-Normalized Face Strip, 140px Glance Strip), uncovering exact `90° ± 25.5°` mirrored diagonal lighting on Official `Ema_003 (115.0°)` & `Hiro_003 (64.1°)` vs our pure vertical `88°` lighting, Hanna's flat forehead (`11.7` vs `35.6`), and secondary outline clutter (`2.19×`); packaged `scripts/sculpt-diagonal-lighting.ps1` (with dark-floor guard `vv < 0.24`, skin-weighted cool lilac brow shadow, temple-rose de-clutter, and Hiro/Ema-style lit-side rim bounces) + `scripts/audit-style-perception.ps1`, bringing **ALL 4 poses (`Hanna_003/002` & `Sherry_003/002`) to `7/7 PASS` (`28/28` total!)**, `Focus/Sec = 3.03×–3.82×`, `Top3Rest = 66%–77%`, and mirrored Dodge lighting (`72.4° ↔ 106.3°`), while feeding 3-tier diagonal Notan sketches & wide lost-and-found brushwork back into Phase 1/Phase 3 for future characters.
- **`v12.1` (Zero-Plateau Dual-Gaussian Optical Rim Glow & Real-Gameplay Bright-Board Calibration)**: Diagnosed in-game jarring edge halo (`v1.0.0`) back to (1) raw sRGB→linear Alpha gamma inflation ($x^{1/2.2}$) on extracted `ema_lum`/`hiro_lum`, (2) `dilate=5` + `gain=1.15` creating a `9 px` solid opaque sticker band clogging Hanna's ribbons/neck cutouts, (3) constant `0.75` runtime alpha vs original slow ramp-in, and (4) fluorescent green `Rec.709 Y = 0.89` glare over Astral Party's translucent bright battle board; upgraded `scripts/build-lum-shadow.ps1` to zero-dilation dual-band Gaussian (`σ=2.0/5.2`, `0 px` hard plateau matching official `CutIN_Ema2`), tuned runtime `CharLum` peak to `0.55f`, and balanced all 4 `LumTint` colors (`#F2AEEE` / `#F87076` / `#A2D46C` / `#6EB6F2`).
