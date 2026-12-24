# Design System: Agent-X

**Direction:** Solid State. A bench instrument: a dark chassis, metal plates held by screws, glass displays, rubber keys, lamps.
**Reference:** [STX-Downloader](https://github.com/Git-Rocky-Stack/STX-Downloader), the owner's other app. Agent-X shares its materials and its precision, not its layout.
**Governs:** `src/AgentX.App` (WinUI 3), `src/AgentX.Mobile` (Android companion) and `browser-extension`.
**Replaces:** the Command Console system of v2.2.0 (stencil type, armed red, hex bolts). It is in the git history of this file.

The XAML resources are the source of truth for values. This document says what they mean and when to use them.

---

## 1. Product context

- **What it is:** local-first AI document intelligence for Windows. It reads a personal archive, answers from it, and keeps it on the machine.
- **Who uses it:** one person working their own archive: a researcher, a builder, an analyst. Closer to an engineer at an instrument than to a visitor in an app.
- **Mode:** operate. People come to finish a task, often the same one every day. Orientation, state and the next step come before expression.
- **The one thing to remember:** a precision instrument that tells the truth about itself.

## 2. Principles

1. **Everything is made of something.** A surface is chassis, plate, tray, glass, rubber or lamp. If it is none of these, it does not belong.
2. **Amber is yours, cyan is the machine's.** What the user typed or chose glows amber. What the app reports glows cyan.
3. **One control for one thing.** The same action looks the same, is called the same and sits in the same place on every page.
4. **Nothing to report means nothing shown.** No empty plates, no zero badges, no decorative lamps.
5. **Never claim what was not read.** A state that could not be read is said to be unreadable. A result is reported only after it happened.
6. **Words, not pictures.** No icons, glyphs, emoji or em dashes. A control is named by its label.
7. **No pills.** A choice is a rubber key, a latching key, a radio lamp or a drop-down, all with machined corners.

## 3. Materials

| Material | What it is for | Made by |
|---|---|---|
| **Chassis** | The window behind the plates. Never carries text | `WindowBackgroundBrush` |
| **Plate** | A titled area of a page. Brushed metal, four screws, 6 px gap to the next plate | `Faceplate` and the `*PlateStyle` styles |
| **Tray** | A shallow recess in a plate: a list item, a status block | `Tray`, `TrayStyle` |
| **Display** | Dark glass with a phosphor reading: figures, answers, code, machine output | `Display`, `GlassPane` |
| **Field** | Amber glass the user writes on: text boxes, drop-downs | `InputTextBoxStyle`, implicit `ComboBox` |
| **Rubber key** | Any action | `SecondaryButtonStyle`, `AccentButtonStyle`, `GhostButtonStyle` and their compact forms |
| **Latching key** | Something that is on or off, or one of a few fixed filters. A lit slit shows it is on | `GhostToggleButtonStyle`, `FilterKeyStyle`, `TabRadioButtonStyle` |
| **Bat switch** | A setting that takes effect at once | implicit `ToggleSwitch` |
| **Small key** | A choice on a form that waits for Save, or a check in a list. A lit slit shows it is on | implicit `CheckBox` |
| **Lamp** | One state | `Led`, `StatusLamp`, `LampTile` |
| **Meter, digits** | A live level; the counts on the strip | `SegmentMeter`, `DigitReadout` |

Rules:

- Plates never nest. A tray may stand on a plate, glass may stand on a plate or in a tray, nothing stands on glass except its own reading.
- A titled section sits directly on the plate. Trays are for list items, figures and status blocks only.
- Rubber keys never stand on glass.
- Light falls from above: a bright upper edge, a dark lower edge, and engraving lit from below. No soft drop shadows, no blur, no translucency.
- The pictures of the metalwork are in `Assets/Hardware` and are shared by every control that shows them.

| Value | Dark plate | Light plate |
|---|---|---|
| Face | `#3A3D41` to `#1D1F22` | `#E0E2E5` to `#A6AAAF` |
| Upper and lower edge | `#33FFFFFF`, `#CC000000` | see `Hardware.xaml` |

Glass, rubber, lamps and fields are the same in both themes: an instrument's display does not turn white in daylight.

## 4. Color

Color carries meaning, and each meaning has one color.

| Color | Meaning | Where |
|---|---|---|
| **Cyan** `#8AE8FF`, dim `#55B3D2` | The machine reports this | Readings and lettering on displays |
| **Amber** `#FFC865` | The user typed or chose this | Fields and their contents; the user's own messages |
| **Blue** `#49C8FF` | The main action, the current choice, the keyboard focus, work in progress | Lit pads, the selected row, the focus ring, proportion bars, the `Scope` lamp |
| **Green lamp** | Running, or in order | `Go` |
| **Amber lamp** | Waiting, or needs a look | `Hold` |
| **Red lamp** | A fault, never anything else | `NoGo` |
| **Dark lamp** | Switched off, empty, or not there yet | `Off` |

- Text on a plate uses `TextPrimaryBrush`, `TextSecondaryBrush` or `TextTertiaryBrush`. Text on glass uses only the `Well*` and `Lcd*` brushes. Lettering on a lit row uses `VoidBrush`.
- Color never carries a meaning alone: a lamp has its word beside it, marks of different kinds differ in shape, a selected row is also announced.
- "Needs attention" is for a fault or something waiting, never for an optional feature that is switched off.
- Code on a display has four inks: names cyan, keywords bright, texts and numbers amber, comments and operators dim.
- Annotation colors are content the user chose. They live in `Helpers/AnnotationInk.cs` and are exempt from this palette.
- No purple, no gradients as decoration, no hues outside this table.

## 5. Type

Two faces, both part of Windows, so nothing is bundled.

- **Segoe UI** (`FontPrimary`): everything on metal.
- **Consolas** (`FontMono`): everything on glass, so digits stand in columns.

| Style | Size | Use |
|---|---|---|
| `PageTitleStyle` | 20 bold, engraved, spaced 180 | The page's name, once, with a milled line |
| `OpenItemTitleStyle` | 22 semibold | The name of the item that is open. As the user wrote it |
| `DialogTitleStyle` | 14 bold, engraved | A dialog's title |
| `SectionTitleStyle` | 12 bold, engraved, spaced 220 | A section, with a milled line |
| `HeadingMediumStyle`, `HeadingSmallStyle` | 18, 15 semibold | Headings below a section |
| `BodyStyle`, `BodyStrongStyle`, `BodySecondaryStyle` | 14, line 22 | Running text |
| `BodySmallStyle`, `CaptionStyle`, `CaptionStrongStyle` | 12 | Notes and captions |
| `PlateLabelStyle` | 11, engraved | The label over a field or a reading |
| `NoteLabelStyle` | 10, engraved | The smallest lettering; units and scales |
| `StreamStyle`, `StreamDimStyle` | 14 and 12, mono | Text the machine wrote |
| `LcdStyle`, `DisplayRowStyle` | 13, mono | Readings and rows on glass |

- Sizes come from these styles, never from a page (`TypographyComesFromStylesTests`).
- Engraved lettering is capitals. The text is stored in ordinary case and `EngravedLabel` makes the capitals, so translators and screen readers get ordinary words.
- Names the user chose, file names and model names are never put in capitals. On a key, set `controls:Legend.KeepsCase="True"`.
- Seven-segment digits are for the counts on the instrument strip only.
- An answer in a chat has two heading sizes, 18 and 15, whatever depth the model wrote.
- Reading columns are 760 wide at most.

## 6. Space and layout

- **Grid:** multiples of 4. The 6 px between plates (`ChassisEdge`, `PlateGap`) is the one exception.
- **Rhythm:** 36 between the sections of a page, 16 inside a section (20 on forms), 8 from a label to its field, 12 from a key to its result.
- **Two halves of a row** stand 36 apart. Number fields share a row instead of filling the column.
- **Every column starts at the plate's left margin.** Nothing is centered on the page.
- **Column widths:** 1640 for consoles and lists, 880 for forms, 760 for reading.
- **Every page title stands on the same line.** The page's own keys stand beside it, at the top right of the column. The first title of a side plate stands there too (`SidePlateTitleStyle`), so the milled lines run on from plate to plate.
- **List and detail:** the list plate is 260 wide, 300 from 960 and 320 from 1280. Side plates follow the same steps. The width is set on the column, never on the plate.
- **Narrow windows:** the main window is never smaller than 960 by 600 (`WindowPlacement`), and every page works at that size. Below 1222 the rail folds away and the Menu key opens it for one choice (`RailFold`). The strip leaves out its counts, a page's keys go below a title they do not fit beside (`PageHead`), and rows of keys wrap (`FlowPanel`). Nothing is cut that has room somewhere else.
- **Long forms** keep their save key in a footer that does not scroll.
- **Corners:** cards 2 (`RCard`), controls 4 (`RControl`), pads 6 (`RPad`), overlays 8 (`ROverlay`).

### The rail

A display let into the left plate. Rows are 28 high, grouped under dim headings, and the current page is a lit row. A name has room for 24 letters (`EveryRailName_FitsItsRow`). The scroll bar has a lane of its own.

### The instrument strip

One line at the bottom: the Menu key, the model in use, two counts, and one lamp each for the inbox, sync, jobs, backup and local work. While a workspace profile is in use, the model's display is wider and names it at its right end, in the dim ink. Pointing at a lamp says its state in words, and a click opens the page that explains it.

## 7. Controls

- **Keys** are 44 high, 36 in toolbars. One lit key per page: the thing most people came to do. Everything else is unlit. In a confirmation, Cancel is the lit default.
- **The words on a key are never cut.** Words too long for their key go on to a second line. Only a name the user typed ends at a set width.
- **A key is live only when it can do something.** Save lights up once something changed.
- **Keys that act on a thing** appear when the thing exists: a reply's keys come when the reply is finished.
- **Lists of one choice** are vertical radio lamps. Lists that open an item show a lit row. A list as wide as its plate has one row per thing, not a card: the name with one line below it, the figures in columns, the lamp or key at the end, and a milled line under each row (`RowLineStyle`). A short fixed set of filters is a bank of latching keys. A long list the user made is a drop-down whose first entry is "all" or "none". Rarer filters stand in a tray behind an Advanced key, which says how many of them are set (`AdvancedFilters.Label`).
- **Pickers over everything** (command palette, Jump To) are a dialog with one field over one display. The best match is first and lit.
- **Results** stand beside the key that caused them (`OutcomeNote`), say what happened, and are announced to screen readers. A failure says what to try next; the reason goes to the log.
- **Copy keys** say "Copied" on themselves (`CopyButton`).
- **Downloads** show their progress and a Cancel key where they were started.
- **Dialogs** wear a plate (`PlateDialogStyle`) and open through `DialogHost`, one at a time. Every deletion asks first.
- **Empty states** stand on the plate, left-aligned: one line that says what is missing and one key that fixes it. "Nothing matches" and "nothing yet" are different texts, and neither appears when the list could not be read.
- **Marks in the knowledge graph** differ in shape: a disc is a document, a square a collection, a diamond a tag (`GraphMark`).
- **Focus** is a blue ring, with a dark line between the ring and a lit row. On a display it is `GlassRingBrush`, bright in both themes; on metal it is `RingBrush`, dark in Light.

## 8. Motion

Things move the way hardware does: briefly, in place, and only when touched.

| What | How |
|---|---|
| A key pressed | travels 3 px in 70 ms, back in 70 ms; a latching key 2 px |
| Hover | fades in over 120 ms |
| A radio lamp | lights in 50 ms |
| A lamp that changes state | strikes like a tube, 460 ms in all |
| A lamp for work in progress | blinks, 1.15 s per period |
| A meter | reaches a new level in about 300 ms |
| Pages, lists, the palette | no motion: they are there at once |

When Windows has animations switched off, lamps, blinks and meters go straight to their new state.

## 9. Words

- Plain words a person would use. No internal names, no marketing, no jokes.
- A page is called by its name on the rail everywhere: keys that open it, the guide, notices.
- One thing has one name within each language. `TextsKeepOneVoiceTests` holds the ones that drifted before.
- A button is called a button. "Key" in a text means a keyboard key or an API key.
- German, Spanish and French address the reader formally.
- Each language uses its own quotation marks. No separators such as ` | ` or ` - `; use a colon, a comma or a second line. No trailing dots on work in progress.
- Counts read "Documents: 4", so no language needs plural forms.
- Words in dates follow the app's language. Figures, times and short dates follow the Windows regional format.
- Shortened texts end at a word (`Excerpt`). File types are written as `FileTypeHelper.GetLabel` gives them.

## 10. Themes

- **Dark** is the default. **Light** changes the metal and the lettering on it; the glass stays dark.
- **High Contrast** drops the metalwork. Everything binds to `SystemColor*`:
  - surfaces are flat and outlined, keys are as large as their outline, with corners of 4 and no travel
  - the main key is filled with Highlight; disabled, it is an outline
  - hover and the selected row are outlines, not fills
  - a lamp is a disc when running or in order, a square when waiting or at fault, a ring when off
  - digits and meters are plain text and a plain bar, and code has one ink
- Brushes that differ between themes are read through `ThemeResources` for the element's own theme, never cached for the app.

## 11. The other surfaces

- **Android companion:** the same plates, glass and lamps, drawn by `DrawnSurface`. It uses the platform's sans and mono faces and has no hover. Its tab bar is a bank of latching keys.
- **Browser extension:** one plate, 6 px of chassis around it, a display for the page's title and a lamp for the connection, in both color schemes.

## 12. Never

- icons, glyphs, emoji, em dashes, bullets drawn as symbols
- pills, badges, chips, count bubbles
- cards inside cards, card grids as a page's layout, centered columns
- soft shadows, blur, translucency, glows that mean nothing
- a lamp or a meter that is not bound to live data
- a success that was not checked, a state that was not read
- a tooltip that repeats the label
- placeholder text as the only label of a field (a search or filter over the list below it, and the box a message is written in, need no other label)

## 13. What holds it in place

The tests in `tests/AgentX.Tests/CodeQuality` read the XAML and the texts and fail when a page leaves the system. The main ones: `NoIconsAnywhereTests`, `TypographyComesFromStylesTests`, `SpacingIsOnTheFourPixelGridTests`, `MachinedRadiusStopsTests`, `PageColumnsKeepOneRhythmTests`, `ButtonsShareOneFamilyTests`, `DialogsWearThePlateTests`, `AccentMeansSelectionTests`, `NoBannedPaletteHuesTests`, `PageTextsAreLocalizedTests`, `TextsKeepOneVoiceTests`, `NavRailParityTests`, `NoUnwiredInteractiveControlsTests`.

After a visual change: build for x64, run those tests, and look at the page in Dark, Light and High Contrast.

## 14. Decisions

| Date | Decision | Why |
|---|---|---|
| 2026-07-05 | High Contrast is exempt from the hardware look | It has to follow the user's own system colors |
| 2026-09-06 | Annotation colors are content | The five names are stored with the user's notes, so "purple" has to stay purple |
| 2026-09-06 | Spacing is on a grid of 4 | 767 values stood between the steps |
| 2026-09-06 | The palette takes its pages from the rail | A second list had drifted away from the first |
| 2026-12-23 | No icons at all, the rail included | More than 650 font icons repeated the label beside them, and 57 buttons had no words |
| 2026-12-23 | Solid State replaces Command Console | The owner disliked the old look and asked for the direction of STX-Downloader |
| 2026-12-23 | Armed red is gone; red means a fault | Red stood for both "live" and "wrong", and people cannot read both |
| 2026-12-23 | Two system faces instead of four bundled ones | The instrument look comes from the materials. Four faces competed with it and added 5 MB |
| 2026-12-23 | Columns start at the left margin | Centered columns moved with every page change |
| 2026-12-23 | Pages and lists appear without motion | They are opened many times a day, and metal plates do not slide |
| 2026-12-23 | Graph marks differ in shape | Three close colors could not be told apart, least of all in High Contrast |
