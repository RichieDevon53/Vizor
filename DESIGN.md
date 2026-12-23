---
name: Inky
description: Monochrome quick-ask for Windows; answers are written in ink on white brush strokes.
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
  brush-paper: "#FCFCFC"
  brush-tint: "#E8E8E8"
  soft-ink: "#5C5C5C"
typography:
  input:
    fontFamily: "Segoe UI Variable Display, Segoe UI, sans-serif"
    fontSize: "12.5pt"
    fontWeight: 400
  heading:
    fontFamily: "Segoe UI Variable Display, Segoe UI, sans-serif"
    fontSize: "12.5pt"
    fontWeight: 700
  body:
    fontFamily: "Segoe UI Variable Text, Segoe UI, sans-serif"
    fontSize: "10.5pt"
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
    fontSize: "9.25pt"
    fontWeight: 400
rounded:
  keycap: "6px"
  control: "7px"
  icon: "8px"
  window: "16px"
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
  keycap:
    backgroundColor: "{colors.ink}"
    textColor: "{colors.meta-grey}"
    typography: "{typography.mono}"
    rounded: "{rounded.keycap}"
    height: "22px"
---

# Design System: Inky

## Overview

**Creative North Star: "Ink on a brush stroke"**

A dark palette takes one question and lets go of a single drop of ink. The drop falls to the corner of the screen, a brush lays down white, and the answer is written on it. Everything is black, white, and the greys between. The dark palette is where you ask; the white stroke is where you read.

The answer must never slow down the work: it takes no focus, stays out of the centre, and the pen speeds up whenever the stream gets ahead of it.

## Colors

- **Ink** (#0A0A0A): palette surface, and answer text on the stroke.
- **Raised, Hover Wash, Press Wash, Hairline, Outline**: the palette's dark steps.
- **Meta, Label, Secondary, Body Grey**: text on ink.
- **Paper** (#F5F5F5): the strongest element on the palette: primary button, switch on, the mark.
- **Brush Paper** (#FCFCFC): the stroke. **Brush Tint** (#E8E8E8): code on the stroke. **Soft Ink** (#5C5C5C): footer and status text on the stroke.

**The No-Hue Rule.** No hue anywhere, including errors. Errors are named in bold words with a way forward.

## Typography

Segoe UI Variable Display for the question and headings, Segoe UI Variable Text for everything else, Cascadia Mono for code and keycaps only. Answers are 10.5pt on a 24 px line and scale with the text size setting. Answers are never set in a handwriting face: the motion carries the idea of writing, the letters stay readable. Labels are sentence case.

## Layout

- **Palette:** 744 px wide, centred, 34% down the monitor under the cursor. 64 px header over one panel (Home or Settings). Settings pairs fields in two columns.
- **Answer:** 560 px wide, bottom right or bottom left, up to 70% of the working area. It grows upward from a fixed footer; longer answers scroll.

## Elevation

The palette is flat. The stroke has one soft, offset shadow so it separates from white windows.

## Components

- **The Mark:** an ink drop on a ragged white stroke. Shared geometry: `Theme.DropPath`, `Theme.DrawMark`, `scripts/generate_icon.py`.
- **Brush stroke:** one pass per text line, built from bristle lanes. Solid under the text, ragged only at the two ends. Neighbouring strokes overlap so no gap shows between lines.
- **Footer:** text actions in soft ink; hover darkens the word and draws a line under it.
- **Pointer:** a hand-drawn loop, a short arrow, and a title on a scrap of brush paper. Ink with a paper rim on light windows, reversed on dark ones. It never covers its target, lets clicks through, and leaves when that spot on the screen changes.
- **Screen thumbnail:** sits beside the input whenever a screenshot will be sent.
- **Buttons, fields, switches, tray menu:** custom painted on the dark steps. One primary button per view.

## Motion

- **Palette:** in 240 ms, out 130 ms.
- **Drop:** 360 ms arc into the corner. The request is already on its way.
- **Stroke:** 420 ms per line, 46 ms apart. Text never outruns its stroke.
- **Writing:** revealed left to right, faster as the backlog grows.
- **Nib:** the drop at the writing point swells gently while working; the only ambient motion.
- **Pointing:** loop, title, then arrow in 950 ms.
- **Leaving:** 3.2 s fade after the reading time. Hovering brings the answer straight back.

Everything becomes instant when Windows animation effects are off or Animation is set to Off.

## Do's and Don'ts

- **Do** keep colours in `Theme` and check new states with `Inky.exe --demo <state> --shot <png>`.
- **Do** check the stroke over both dark and white windows.
- **Do** render markdown as it streams, without ever showing raw markers.
- **Don't** draw a pointer on a guess: no circle beats a wrong one.
- **Don't** delay an answer for an animation.
- **Don't** take focus from the user's window when answering.
- **Don't** use stock WinForms controls, Unicode glyphs as icons, or all-caps labels.
