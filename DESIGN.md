# Design System: Vizor

**A visor you look through.** Vizor sits between you and the screen like cockpit glass: it takes one question, locks onto what you mean, and prints the answer in the corner. Near-black panels, 1 px lines, one accent.

The look follows chuanqisun's [Helios study](https://code.chuanqisun.com/continuous-ui/): palettes, dot grid, lens, and print-out text. The drawing code is our own.

## Palettes

All colours live in `Theme.Skins`. Controls use roles, never hex values.

| Role | Oblivion (default) | Elite | NASA | Used for |
|---|---|---|---|---|
| Canvas | `#06090E` | `#080705` | `#0B0C0F` | palette background, code |
| Surface | `#0B1017` | `#120F0B` | `#14161B` | answer panel, fields |
| Focus | `#0F1723` | `#1B160F` | `#1B1E25` | the row being looked at |
| Muted | `#080C12` | `#0D0B08` | `#0F1115` | header and footer strips |
| Fg / Fg2 / Fg3 | `#EEF4FB` `#AEBED0` `#7C8DA3` | `#F6F0E6` `#C9BCA7` `#988971` | `#F7F7F3` `#B7BDC6` `#8A919B` | text, controls, labels |
| Border / Strong | `#192330` `#2D3F56` | `#282016` `#4D3D28` | `#252932` `#444B59` | hairlines, outlines |
| Accent | `#38E8FF` | `#FF9E1B` | `#FF4F1F` | live, chosen, newest letters |
| Tension | `#FF4D3D` | `#FF453A` | `#E5B94E` | failed, and nothing else |
| Radius | 2 px | 1 px | 4 px | every corner |

## Type

Space Grotesk for prose and controls, IBM Plex Mono for labels, numbers, models, and code. Both are embedded. Answers are 10.5pt on a 24 px line and follow the text size setting. Labels never go below 8.25pt. Only the name in the header strip is set in spaced capitals. Emoji are drawn with Segoe UI Emoji.

## Parts

- **Mark:** a target frame with a V. `Theme.DrawMark` and `scripts/generate_icon.py` share the geometry.
- **Panel:** header strip with a dot, the name, and a real reading on the right; body; footer strip with text actions; corner brackets on the outline.
- **Palette:** 744 px wide, 34% down the monitor. The header always says where the next question goes.
- **Recent:** a fisheye list of fixed height. The row under the mouse takes the spare room and shows how its answer began.
- **Answer:** starts as a 300 px status card and opens into a 520 px panel. The top edge runs down until it leaves by itself.
- **Target lock:** brackets around the thing on screen, a line, and a tag with its name and the model's confidence. Always drawn with a dark rim, because the accent disappears on white windows. It never covers its target and lets clicks through.
- **Widget:** 348 px wide. Header, recorder strip, five tabs, body, footer. Every tab has the same height, so tabs never move under the cursor. Red marks only what failed, went silent, or needs a person.
- **Reply box:** the only part of the widget that takes the keyboard, and only after a click on Reply.
- **Meter:** thin bars lit up to a real value.
- **Step bar:** one segment per item on the agent's to-do list. Finished ones are lit, the running one breathes. It is hidden when there is no list.

## Motion

Exponential easing, no bounce. Everything is instant when Windows animations are off or Animation is set to Off.

- The palette shrinks and travels to the corner in 300 ms, where it is the answer. The request is already on its way.
- Text prints left to right without shifting; the newest two letters are in the accent. Printing speeds up with the backlog.
- Target lock: brackets close in, then the line, then the tag, in 950 ms.
- Lens: follows the cursor over Recent, pushes the grid dots aside, and stays under the words.

## Rules

- Decoration carries data. A bar, meter, or number must show something real.
- Never put grid dots or lens lines on top of text.
- Never delay an answer for an animation, and never take focus when answering.
- Never draw a target on a guess.
- Render markdown as it streams, without showing raw markers.
- Check every new state in all three palettes: `Vizor.exe --demo <state> --theme <oblivion|elite|nasa> --shot <png>`.
