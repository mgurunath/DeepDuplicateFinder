# Create three SVG logo concepts for "Jaitra Software Services (JSS)".
# Fonts referenced: Nunito (free, rounded), Arial Rounded MT (fallback), Arial/Helvetica.
# We'll generate:
# 1) J_Monogram_Circle.svg
# 2) JSS_Rounded_Monogram.svg
# 3) Jaitra_Wordmark_Stacked.svg
# Plus a brand README with palette and usage tips.

import os, textwrap, json, math, base64
base = "/mnt/data/JSS_Logo_Concepts"
os.makedirs(base, exist_ok=True)

palette = {
    "Navy":"#0B1021",
    "Indigo":"#6A5AE0",
    "Violet":"#7C4DFF",
    "ElectricCyan":"#00E5FF",
    "Saffron":"#FF8A00",
    "CoolGray":"#A7B0C0",
    "White":"#FFFFFF"
}

# 1) J Monogram inside gradient circle
svg1 = f'''<svg xmlns="http://www.w3.org/2000/svg" width="720" height="480" viewBox="0 0 720 480">
  <defs>
    <linearGradient id="g1" x1="0%" y1="0%" x2="100%" y2="100%">
      <stop offset="0%" stop-color="{palette['Violet']}"/>
      <stop offset="100%" stop-color="{palette['ElectricCyan']}"/>
    </linearGradient>
    <linearGradient id="g2" x1="0%" y1="0%" x2="0%" y2="100%">
      <stop offset="0%" stop-color="{palette['ElectricCyan']}"/>
      <stop offset="100%" stop-color="{palette['Indigo']}"/>
    </linearGradient>
    <filter id="softGlow" x="-50%" y="-50%" width="200%" height="200%">
      <feGaussianBlur stdDeviation="6" result="blur"/>
      <feMerge>
        <feMergeNode in="blur"/>
        <feMergeNode in="SourceGraphic"/>
      </feMerge>
    </filter>
  </defs>
  <rect width="100%" height="100%" fill="{palette['Navy']}"/>
  <!-- Gradient ring -->
  <g transform="translate(140,60)">
    <circle cx="200" cy="180" r="145" fill="none" stroke="url(#g1)" stroke-width="24"/>
    <!-- Inner J glyph built from a rounded path (font-independent) -->
    <path d="M 205 60
             L 205 265
             C 205 295, 230 315, 265 315
             L 315 315
             C 327 315, 337 325, 337 337
             C 337 349, 327 359, 315 359
             L 260 359
             C 203 359, 163 325, 163 270
             L 163 60
             C 163 48, 173 38, 185 38
             L 185 38
             C 197 38, 205 48, 205 60 Z"
          fill="url(#g2)" filter="url(#softGlow)"/>
  </g>
  <!-- Wordmark -->
  <text x="360" y="420" text-anchor="middle"
        font-family="Nunito,'Arial Rounded MT',Arial,Helvetica,sans-serif"
        font-size="42" font-weight="700" fill="{palette['White']}">Jaitra Software Services</text>
</svg>'''
open(os.path.join(base,"J_Monogram_Circle.svg"),"w",encoding="utf-8").write(svg1)

# 2) JSS Rounded Monogram: three smooth strokes: J + S + S (stroke with round caps)
svg2 = f'''<svg xmlns="http://www.w3.org/2000/svg" width="800" height="480" viewBox="0 0 800 480">
  <defs>
    <linearGradient id="jssGrad" x1="0%" y1="0%" x2="100%" y2="0%">
      <stop offset="0%" stop-color="{palette['Violet']}"/>
      <stop offset="50%" stop-color="{palette['Indigo']}"/>
      <stop offset="100%" stop-color="{palette['ElectricCyan']}"/>
    </linearGradient>
  </defs>
  <rect width="100%" height="100%" fill="{palette['Navy']}"/>
  <!-- J stroke -->
  <path d="M 100 80 L 100 300 
           C 100 350, 140 380, 195 380 
           L 245 380"
        fill="none" stroke="url(#jssGrad)" stroke-width="36" stroke-linecap="round" stroke-linejoin="round"/>
  <!-- First S -->
  <path d="M 310 120 
           C 390 60, 480 60, 540 120
           C 590 170, 520 210, 480 230
           C 420 260, 380 300, 430 340
           C 500 400, 610 360, 650 320"
        fill="none" stroke="url(#jssGrad)" stroke-width="36" stroke-linecap="round" stroke-linejoin="round" opacity="0.95"/>
  <!-- Second S (slightly offset) -->
  <path d="M 320 170 
           C 400 110, 500 110, 560 170
           C 610 220, 540 260, 500 280
           C 440 310, 400 350, 450 390
           C 520 450, 630 410, 670 370"
        fill="none" stroke="{palette['ElectricCyan']}" stroke-width="20" stroke-linecap="round" stroke-linejoin="round" opacity="0.75"/>
  <text x="400" y="450" text-anchor="middle"
        font-family="Nunito,'Arial Rounded MT',Arial,Helvetica,sans-serif"
        font-size="42" font-weight="800" fill="{palette['White']}">JSS — Jaitra Software Services</text>
</svg>'''
open(os.path.join(base,"JSS_Rounded_Monogram.svg"),"w",encoding="utf-8").write(svg2)

# 3) Wordmark Stacked with accent saffron dot and subtle arrow in R (progress)
svg3 = f'''<svg xmlns="http://www.w3.org/2000/svg" width="900" height="420" viewBox="0 0 900 420">
  <defs>
    <linearGradient id="wmGrad" x1="0%" y1="0%" x2="100%" y2="0%">
      <stop offset="0%" stop-color="{palette['Violet']}"/>
      <stop offset="100%" stop-color="{palette['ElectricCyan']}"/>
    </linearGradient>
  </defs>
  <rect width="100%" height="100%" fill="{palette['Navy']}"/>
  <!-- Wordmark -->
  <g transform="translate(60,130)">
    <text x="0" y="0" font-family="Nunito,'Arial Rounded MT',Arial,Helvetica,sans-serif"
          font-size="132" font-weight="900" fill="url(#wmGrad)">Jaitra</text>
    <!-- saffron i-dot -->
    <circle cx="138" cy="-36" r="10" fill="{palette['Saffron']}"/>
    <!-- subtle progress arrow carved from R (drawn as path overlay) -->
    <path d="M 520 -10 l 50 0 l -18 -18 l 18 18 l -18 18"
          fill="{palette['ElectricCyan']}" opacity="0.9"/>
    <text x="4" y="70" font-family="Nunito,'Arial Rounded MT',Arial,Helvetica,sans-serif"
          font-size="36" font-weight="700" fill="{palette['CoolGray']}">Software Services</text>
  </g>
</svg>'''
open(os.path.join(base,"Jaitra_Wordmark_Stacked.svg"),"w",encoding="utf-8").write(svg3)

# Brand README
readme = f"""# JSS — Brand Kit (Draft)

## Color Palette
- Navy: {palette['Navy']} (Primary background)
- Indigo: {palette['Indigo']} (Brand hue)
- Violet: {palette['Violet']} (Gradient start)
- Electric Cyan: {palette['ElectricCyan']} (Highlight/energy)
- Saffron: {palette['Saffron']} (Accent/dot/CTA)
- Cool Gray: {palette['CoolGray']} (Secondary text)
- White: {palette['White']} (On dark)

**Gradients**
- Core: Violet → Electric Cyan
- Secondary: Indigo → Electric Cyan

## Typography
- Primary: **Nunito** (Rounded, Google Fonts, free)
- Fallbacks: **Arial Rounded MT**, **Arial/Helvetica**
- Weight usage: 900 for wordmark, 700 for subheads, 400–600 for body.

## Lockups Included
1. `J_Monogram_Circle.svg` — compact icon + optional wordmark.
2. `JSS_Rounded_Monogram.svg` — expressive monogram of J + S + S strokes.
3. `Jaitra_Wordmark_Stacked.svg` — headline wordmark with saffron i-dot and progress arrow.

## Spacing & Min Size
- Clearspace: height of the `J` dot around all sides.
- Min icon size: 24px; Min wordmark width: 160px.
- On dark backgrounds use full-color; on light use Indigo/Cyan or solid Indigo.

## Do / Don’t
- ✅ Keep gradients at 45° or horizontal.
- ✅ Use saffron accent sparingly (i-dot, CTA).
- ❌ Do not stretch or recolor the monogram ring unevenly.
- ❌ Avoid drop shadows on small sizes; rely on crisp contrast.

## Files
- Vector: SVG (scales infinitely, easy to recolor).
- Fonts: Install **Nunito** for perfect fidelity. Fallbacks are rounded.

— Generated for Guru (Jaitra Software Services)
"""
open(os.path.join(base,"README.md"),"w",encoding="utf-8").write(readme)

# Provide a directory listing for convenience
import os, pandas as pd
files = sorted(os.listdir(base))
df = pd.DataFrame({"Files": files})
from caas_jupyter_tools import display_dataframe_to_user
display_dataframe_to_user("JSS Logo Concepts — Files", df)

base
