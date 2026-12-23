---
name: Jev Palette
description: Monochrome tray quick-ask palette for Windows — ink, paper, and one breathing caret.
colors:
  ink: "#0A0A0A"
  raised: "#141414"
  hover-wash: "#1C1C1C"
  press-wash: "#242424"
  hairline: "#262626"
  outline: "#3E3E3E"
  meta-grey: "#8A8A8A"
  label-grey: "#A0A0A0"
  secondary-grey: "#C6C6C6"
  body-grey: "#DEDEDE"
  paper: "#F5F5F5"
typography:
  input:
    fontFamily: "Segoe UI Variable Display, Segoe UI, sans-serif"
    fontSize: "12.5pt"
    fontWeight: 400
  heading:
    fontFamily: "Segoe UI Variable Display, Segoe UI, sans-serif"
    fontSize: "11pt"
    fontWeight: 700
  body:
    fontFamily: "Segoe UI Variable Text, Segoe UI, sans-serif"
    fontSize: "10pt"
    fontWeight: 400
  control:
    fontFamily: "Segoe UI Variable Text, Segoe UI, sans-serif"
    fontSize: "8.5pt"
    fontWeight: 400
  label:
    fontFamily: "Segoe UI Variable Text, Segoe UI, sans-serif"
    fontSize: "8pt"
    fontWeight: 400
  mono:
    fontFamily: "Cascadia Mono, Consolas, monospace"
    fontSize: "9pt"
    fontWeight: 400
rounded:
  keycap: "6px"
  control: "7px"
  option: "8px"
  icon: "8px"
  window: "16px"
  pill: "999px"
spacing:
  gutter: "18px"
  header: "64px"
  stack-tight: "6px"
  stack: "9px"
  stack-loose: "12px"
components:
  button-primary:
    backgroundColor: "{colors.paper}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    height: "29px"
    padding: "0 18px"
  button-secondary:
    backgroundColor: "{colors.raised}"
    textColor: "{colors.secondary-grey}"
    rounded: "{rounded.control}"
    height: "28px"
    padding: "0 14px"
  button-secondary-hover:
    backgroundColor: "{colors.hover-wash}"
    textColor: "{colors.paper}"
  button-quiet:
    backgroundColor: "{colors.ink}"
    textColor: "{colors.meta-grey}"
    rounded: "{rounded.control}"
    height: "24px"
    padding: "0 10px"
  field:
    backgroundColor: "{colors.raised}"
    textColor: "{colors.body-grey}"
    rounded: "{rounded.control}"
    height: "28px"
    padding: "0 10px"
  option-row:
    backgroundColor: "{colors.raised}"
    textColor: "{colors.body-grey}"
    rounded: "{rounded.option}"
    height: "36px"
    padding: "0 12px"
  badge:
    backgroundColor: "{colors.ink}"
    textColor: "{colors.secondary-grey}"
    rounded: "{rounded.pill}"
    height: "24px"
    padding: "0 11px 0 10px"
  badge-error:
    backgroundColor: "{colors.paper}"
    textColor: "{colors.ink}"
    rounded: "{rounded.pill}"
    height: "24px"
  keycap:
    backgroundColor: "{colors.ink}"
    textColor: "{colors.meta-grey}"
    typography: "{typography.mono}"
    rounded: "{rounded.keycap}"
    height: "22px"
---

# Design System: Jev Palette

## Overview

**Creative North Star: "Ink & Caret"**

Jev Palette is a sheet of ink that appears over whatever you are doing, takes one question, and gets out of the way. Everything is black, white, and the greys between. The only thing that ever moves on its own is the caret in the `J_` mark: it breathes while Jev or a model is working and goes solid when the answer lands. The palette should feel like a precise instrument, not a chat app: quiet at rest, fast to open, and fluid in motion.

Colour is not used to carry meaning. State is carried by **shape** (outlined pill vs. inverted pill, solid dot vs. ring vs. breathing dot) and by **words** (`Jev → Jawab langsung`, `Gagal`). That keeps the surface calm and keeps every state legible without colour vision.

Motion is the second material. The window rises 10 px and fades in with an exponential ease-out (240 ms), exits with a short ease-in fade (130 ms, no travel), and re-flows its height between states rather than snapping. Hover washes fade in (120 ms) and out (220 ms). Every tween is time-based on a Stopwatch, so a dropped frame never stretches an animation, and all motion collapses to instant when Windows "Animation effects" is off.

**Key Characteristics:**
- Pure monochrome: ink `#0A0A0A` surface, paper `#F5F5F5` for the single strongest element per view.
- One authored motion moment (the breathing caret) plus fluid structural motion (open, close, height, hover, switch).
- Native-feeling density: 744 px wide, 64 px header, 18 px gutters.
- Custom-painted controls only; no stock WinForms chrome, no system-blue selection.

## Colors

A strict grey ramp between ink and paper; nothing else is allowed in the palette.

### Neutral
- **Ink** (#0A0A0A): window surface, header, and every panel background.
- **Raised** (#141414): fields, option rows, secondary buttons, tray menu background.
- **Hover Wash** (#1C1C1C) / **Press Wash** (#242424): transient fills on hover and press, always faded rather than snapped.
- **Hairline** (#262626): the header divider and resting outlines of fields and secondary buttons.
- **Outline** (#3E3E3E): control outlines that must read at rest (badges, switches, mark tile edge).
- **Meta Grey** (#8A8A8A): timings, model ids, hints, keycap text. 5.7:1 on ink, the floor for any text.
- **Label Grey** (#A0A0A0): field labels and notes.
- **Secondary Grey** (#C6C6C6): secondary button text, badge text, code blocks.
- **Body Grey** (#DEDEDE): answer body and history titles.
- **Paper** (#F5F5F5): input text, bold and headings in answers, the primary button, switch "on", the error badge, and the mark.

### Named Rules
**The One Paper Rule.** Each view has at most one filled paper element at rest (the primary button, the error badge, or an "on" switch group). Paper is emphasis; if two things are paper, neither is.

**The No-Hue Rule.** No hue ever enters the UI, including for errors and success. Errors invert (paper pill, ink text) and say `Gagal`; success says `Tersimpan`.

## Typography

**Display Font:** Segoe UI Variable Display (fallback Segoe UI). Used for the query input and answer headings.
**Body Font:** Segoe UI Variable Text (fallback Segoe UI). Used for answers and controls.
**Mono Font:** Cascadia Mono (fallback Consolas). Only for keycaps, option indices, and code.

### Hierarchy
- **Input** (400, 12.5pt): the question line; the largest text in the app.
- **Heading** (700, 11pt): `#` headings inside answers.
- **Body** (400, 10pt): answer text; bold runs switch to paper.
- **Control** (400, 8.5–9pt): buttons, options, switch captions, history titles.
- **Label** (400, 8pt, sentence case): field labels, section labels (`Riwayat terakhir`), notes.
- **Meta** (400, 7.5–8pt): timings, model ids, keyboard hints.

**The Sentence Case Rule.** No all-caps tracking labels. Section and field labels are sentence case at label size; hierarchy comes from grey value, not shouting.

## Layout

Fixed 744 px width (DPI-scaled), positioned horizontally centred on the monitor under the cursor, 34% down the working area. A 64 px header (mark, input, clear, keycap, settings) sits above a 1 px hairline; one content panel below swaps between Home, Flow, and Settings. Content gutter is 18 px; vertical rhythm uses 6 / 9 / 12 px steps. Window height is derived from content and animates to each new value; answers cap at 470 px and scroll inside.

## Elevation & Depth

Flat. No shadows inside the window; separation is tonal (ink → raised) plus hairlines. The window itself gets the OS rounded corners and DWM frame; the 16 px region radius clips content.

## Shapes

Soft rectangles: 6 px keycaps, 7 px buttons and fields, 8 px option rows and icon buttons, 16 px window, full pills for badges and switches. The mark tile uses a 26% radius. Icons are stroked vectors (1.4 px, round caps): a two-slider "tune" glyph for settings and a plain × drawn from two lines for clear.

## Components

### The Mark (signature)
`J_`: a geometric monoline J (crossbar, stem, squared half-ring hook) in paper on an ink tile with an outline-grey hairline, followed by a detached underscore caret. Shared geometry lives in `Theme.DrawMark` (app) and `scripts/generate_icon.py` (icons). The caret breathes (cosine, 1.2 s period, 18–100% opacity) while `busy`, then eases back to solid.

### Buttons
- **Primary:** paper fill, ink text; hover/press darken toward `#CDCDCD`. Only `Simpan` today.
- **Secondary:** raised fill, hairline outline; hover fades the fill to hover wash, the outline to outline grey, and the text to paper.
- **Quiet:** text-only (`Bersihkan`, `Tutup`); hover reveals a hairline and wash.

### Option rows (clarify)
Full-width 36 px raised rows with a mono index keycap (`1`–`4`, matching Alt+1…4) and left-aligned text; hover brightens keycap and text together.

### Badge
24 px pill. Working: outline + breathing dot. Done via model: outline + solid dot. Local instant answer: outline + ring dot. Error: inverted paper pill with ink text.

### Inputs
The header input is borderless on ink. Settings fields are borderless TextBoxes hosted in a painted raised field whose hairline fades to label grey on focus. The model picker is field-shaped, shows a stroked chevron, and opens the mono menu.

### Switch
28×16 track. Off: raised track, outline, grey knob. On: paper track, ink knob. The knob slides with exponential ease-out (220 ms).

### Tray menu
`MonoMenuRenderer`: raised background, hover wash, hairline separators, paper check strokes.

## Do's and Don'ts

### Do:
- **Do** keep every colour on the ink → paper ramp in `Theme`; add a step there rather than inline `Color.FromArgb`.
- **Do** run every state change through `Motion.Run` (time-based) and keep exits shorter than entries (130 ms vs 240 ms).
- **Do** express state with shape + words (dot vs ring vs breathing, inverted pill for errors).
- **Do** keep the caret as the only ambient animation.
- **Do** render new states with `JevPalette.exe --demo <state> --shot <png>` before shipping and check `--demo motion` frame pacing in `debug.log`.

### Don't:
- **Don't** introduce hues (no indigo, amber, cyan, violet, red, or green), including for errors or success.
- **Don't** use Unicode glyphs (⚙, ✓, ×) as icons; draw strokes.
- **Don't** use all-caps eyebrow labels.
- **Don't** use stock WinForms Buttons, ComboBoxes, or bordered TextBoxes; they bring system blue and bright borders.
- **Don't** call `SelectAll()` on visible inputs; system selection is blue. Put the caret at the end.
- **Don't** blink anything on a hard on/off timer; ambient motion is a smooth cosine.
