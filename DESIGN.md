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
- **Widget:** 420 px wide, the same as its cards and the reply box. Header, recorder strip, five tabs, body, footer. Every tab has the same height, so tabs never move under the cursor. Red marks only what failed, went silent, clashes, or needs a person.
- **Session row:** name, what it does now, then where it was opened and its folder. The row under the mouse shows the whole path.
- **Facts:** up to three lines on a finished card, each from a tool result. A result that cannot be read is called unclear.
- **Network bars:** one bar per check. A lost one is full height and red.
- **Reply and task box:** the only part of the widget that takes the keyboard, and only after a click on Reply or New task.
- **Lounge:** opens at 760 x 570 px and can be resized and snapped. Orbit and TV use the whole window; the other pages grow as one piece, centred on the dot grid. One page per tab, a taskbar window that takes the keyboard. A page stops everything it runs when it is left.
- **Orbit:** planets are sessions, ships are subagents, shots are tool calls. Without events only the slow drift remains.
- **Lesson:** never a hint before the move. A mistake gets a quiet card, the best move gets the target lock.
- **Dive:** one continuous camera from the planet to its city. Everything standing there is something the session did; what is not known is said in words. The sky is the status. Choices work during the flight, and no key answers.
- **City:** height is the number of edits and shape is the kind of file. Vehicles are tool calls: at most 24 are drawn, all are counted. Text inside a building is flat and full size. Times that are not known are never shown. A question from Hermes always stays on top.
- **Bridge:** one camera through the diaphragm of the core. Who waits stands in front and in red; the question is the only large panel. Quota is a thin line per limit in the head of the room, thicker and in the warning colour only when it runs out. Rockets are queued tasks, the window is the network. No key answers, and each new question is held for 600 ms.
- **All games:** the real boards seen through a window, never a second drawing of them. The AI has its own boards. Its pauses are random around what the position asks for; one game that fails stops alone.
- **Draw:** the page belongs to the drawing: tools stay at the edges, and only what is chosen is lit. Inky's lines are in the accent colour, one after another as from a pen. DONE, RUNNING and WAITING on a box come from the real queue.
- **Trophies:** the one page with colours of its own: walnut, warm shelf light, real gold, silver and bronze. The accent only marks progress and what is chosen. Compartments never form a regular grid and no two cabinets side by side share a shape. Nothing is drawn while nothing moves. After a change in `assets/trophy/main.js` run `scripts/make_trophy.py`.
- **Character pictures:** small ASCII animations for five real moments only: no sessions, a used-up limit, a dead server, no connection, a finished queue. They take the palette's colours, never carry invented words, and the hourglass runs with the real time left.
- **Small TV:** a 26 px strip and the picture, always 16:9, lined up with the widget's margin near a screen edge.
- **News:** a paper in his hand is the only sign, never a card or a sound. Headlines open after a click, one at a time, and nothing is fetched during focus or a call.
- **Pet:** an open 3D voxel sea seen from above, without walls or a frame: the ground sinks into dark water before it ends, 880 x 880 x 172 voxels, of which only the visible ones are kept. One art pixel is one voxel, for Inky Visor and the room. Eight lamps in the ring are lit for the sessions at work, and the light follows the clock. He walks to the console to type or write, the dome to read or search, the landing pad to hand work over, and stays in the middle otherwise. The panel on the right lists sessions and earned armour; clicking an arm or row picks one. The same figure sits on the widget, seen from the front. One sun, `Stage.Kx/Ky/Kz` and `KEY` in `make_tank.py`, must stay the same in both: the still world has its traced soft shadows, open sky and metal highlights baked in, and what lives throws its shadow at run time. Moving water light falls only where the sun does. The young ones are lighter than Inky so that they can be told apart. Words in the water stand in front of everything, are never sound or a card, and thin away by themselves.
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
