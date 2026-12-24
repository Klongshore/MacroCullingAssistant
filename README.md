# Macro Culling Assistant

A Windows app for sorting a day of macro shooting before you import it. Point it at a folder or your
memory card and it groups your R7 bursts and focus stacks, scores how sharp each frame is where the
subject is, and suggests which frames to keep and which are blurry. You make the calls with the
keyboard, and your decisions are saved beside the photos as XMP sidecars that Lightroom, Bridge,
darktable and digiKam read.

**It never deletes, edits or renames your photos.** The only files it writes next to them are `.xmp`
sidecars. Moving rejects is a separate button that asks first, moves them into a `_rejects` folder,
and can be put back.

## Run it on Windows

This repo holds the source only, not ready-made exe files. Build one first (see [Building from source](#building-from-source)). There are two kinds:

| Build | Size | Needs |
| --- | --- | --- |
| Standalone | ~55 MB | Nothing. Just run it. |
| Small | ~14 MB | The free **.NET 10 Desktop Runtime (x64)** from Microsoft. Windows offers to download it the first time if it's missing. |

1. Copy the exe somewhere permanent, e.g. `C:\Tools\MacroCullingAssistant\`.
2. Double-click it. Windows SmartScreen may say "Windows protected your PC" because the exe isn't
   code-signed; choose **More info → Run anyway**.
3. Click **Open folder…** (or press Ctrl+O, or drag a folder onto the window) and pick a folder of
   photos or the card itself (`E:\` is fine; **Subfolders** is on, so `DCIM\100CANON` is found).

You can also start it with a folder: `MacroCullingAssistant.exe "D:\Photos\2026-12-14"`.

The first look at a folder reads every photo once to check sharpness, using several processor cores.
Groups appear in the list as soon as they're ready, so you can start reviewing while the rest are
checked. Results are cached, so opening the same folder again is quick.

## What it reads

- **Canon CR3** (R7 and other recent Canon bodies): the app uses the full-size JPEG the camera stores
  inside every CR3. It doesn't develop the raw data, which keeps it fast; that JPEG is what the camera
  shows you on its own screen, so it's a fair picture of focus and blur.
- **JPEG** from any camera.
- **CR3 + JPEG pairs** (RAW+JPEG) are treated as one frame.
- From the camera's details: capture time (to the hundredth of a second), drive mode, the frame's
  place in a burst, **focus bracketing** on/off, shot count and step, the recorded focus distance,
  lens, exposure and whether the flash fired.

Not supported: HEIF/HIF files, the R7's RAW burst "roll" files, older CR2 files and other makers' raw
formats (use their JPEGs).

## Groups

The list on the left shows one row per group, in shooting order:

- **Focus stack** (purple bar): frames shot with the R7's focus bracketing, or a run of frames where
  the recorded focus distance, or the sharp part of the picture, moves steadily from one end to the
  other (a manual stack on a rail or by turning the focus ring). The details panel says which.
- **Burst** (blue bar): frames less than a second apart, or up to 10 seconds apart when they show the
  same scene (handheld macro, one press at a time).
- **Single shot** (grey bar).

A bracketed set never runs past the number of shots you set on the camera, and a change of focal
length or between portrait and landscape always starts a new group.

## Suggestions

Each frame gets a sharpness score from 0 to 100, measured on the **sharpest part of the frame**,
not the whole picture, so a soft background doesn't count against a crisp subject. Roughly:
90-100 is pixel-sharp, 60-90 is sharp at normal viewing size, 40-60 is a little soft, and under 25 is
blurry.

- **Bursts:** the sharpest frame is the **Keeper**; frames almost as sharp are **Alternates**; frames
  much softer than the best are **Blurry**.
- **Focus stacks:** every frame is a **Stack frame** (keep them all, they belong together), except:
  **Misfire** (much darker or brighter than the rest, usually the flash not firing or not recycling in
  time), **Duplicate** (the same as the frame before it) and **Outside subject** (at the start or end
  of the stack, with nothing in focus). Frames softer than their neighbours are marked **Check**.
- **Single shots:** **Keeper** if sharp, **Check** if a little soft, **Blurry** if not.
- Every frame is also checked for **motion blur** (streaks in one direction, from the subject or the
  camera moving), **blown highlights** and **crushed shadows**; the reasons are listed in the details
  panel on the right.

Suggestions are only suggestions. Nothing is decided until you press a key, or accept them with
**A** (this group) or **Accept all…** (every undecided frame, after a confirmation).

## Reviewing

The big view shows the current frame, the strip at the bottom shows the frames of the current group
with each one's score, suggestion and your decision (green border = keep, red border and dimmed =
reject, stars in yellow). The yellow dashed box marks the sharpest area.

| Key | Does |
| --- | --- |
| ← / → | Previous / next frame (runs on into the next group) |
| ↑ / ↓, Page Up / Page Down | Previous / next group |
| Home / End | First / last frame of the group |
| N | Next undecided frame |
| P or K | Keep |
| X | Reject |
| 1 to 5 | Keep with that many stars |
| 0 | Remove the stars |
| U | Clear the decision |
| Shift+P / Shift+X | Keep / reject the whole group |
| A | Accept the suggestions for this group |
| Ctrl+Shift+A | Accept the suggestions for every undecided frame |
| Ctrl+Z | Undo the last decision |
| Z, Space or double-click | Fit / 100%, centred on the sharpest area |
| Mouse wheel, drag | Zoom (25% to 400%), move around |
| F | Focus peaking: red marks the crispest edges |
| R | Show or hide the sharpest-area box |
| I | Show or hide the details panel |
| ? or F1 | This list |

After a decision the app moves to the next frame (you can turn that off in **Settings…**). At 100%,
moving between frames of the same group keeps your place, so you can compare the same eye or hair
across a burst.

The **Show:** list filters the groups: undecided, focus stacks, bursts, single shots, or groups with
suggested rejects.

## How decisions are saved

Each decision is written straight away to a sidecar next to the photo:

- `IMG_1234.xmp`: the name **Lightroom Classic, Bridge and Camera Raw** use for raw files.
- `IMG_1234.CR3.xmp`: the name **darktable and digiKam** use. Turn on **Also write darktable
  sidecars** in Settings; if one already exists, it's always kept up to date.

What goes in:

| Decision | Written as |
| --- | --- |
| Keep | Colour label **Green** (changeable in Settings), plus stars if you gave any |
| 1-5 stars | Rating 1-5, and the keep label |
| Reject | Rating **-1**, which Lightroom and Bridge show as "Rejected" |
| Undecided | Removes the rating and the keep label |

Frames in a focus stack also get the keywords `focus stack` and `focus stack 2026-12-14 10:32:05`
(the stack's start time), so you can find each stack after import. The sharpness score and suggestion
go in their own small section that other apps ignore.

Existing sidecars are updated in place: develop settings, keywords and anything else already in them
are kept. Before the app changes a sidecar for the first time it saves a copy in
`%LOCALAPPDATA%\MacroCullingAssistant\sidecar-backups\`. If a sidecar already says rejected or has
the keep label, the app shows that as your decision when you open the folder.

Notes for Lightroom Classic:

- Import the folder after culling and Lightroom reads the ratings, labels and keywords from the
  `.xmp` files. If the photos are **already in your catalog**, select them and use
  **Metadata → Read Metadata from Files**.
- Lightroom's **Pick/Reject flags** can't be set from outside the catalog. Rejects arrive as rating
  -1 ("Rejected"), and keeps as the green label; a filter on either gets you the same result.
- Lightroom doesn't read sidecars for **JPEG-only** frames (it reads metadata inside the JPEG itself).
  Those decisions are still saved, but for JPEG-only shooting use **Copy keepers…** instead.

## Copy keepers and move rejects

- **Copy keepers…** copies every kept frame (raw, JPEG and sidecars, your choice) to another folder,
  with each focus stack in its own subfolder if you like. It copies; the originals stay where they are,
  and nothing at the destination is overwritten.
- **Move rejects…** moves every rejected frame and its sidecars into a `_rejects` folder next to it,
  after asking. **Nothing is deleted.** **Undo move** puts the last move back. When you're happy,
  delete the `_rejects` folder yourself (it's skipped when you open the folder again).
- If the card's write-protect switch is on, decisions can't be saved and the app tells you; copy the
  photos to your PC first, or slide the switch back.

## Settings

**Settings…** has the grouping gaps, the sharpness thresholds behind the suggestions, the keep label,
default stars, darktable sidecars, stack keywords, and whether to move on after a decision. Grouping
and sharpness changes take effect the next time you open a folder.

Everything the app keeps for itself is in `%LOCALAPPDATA%\MacroCullingAssistant\`: `settings.json`,
the sharpness cache (`cache\`), sidecar backups and the move records that make **Undo move** work.
Deleting that folder resets the app; it doesn't touch your photos or their sidecars.

## What was and wasn't tested

This was built and tested on Linux, so please treat the first session as a trial:

- The sharpness scoring, grouping, stack detection, suggestions, sidecar writing, copying, moving and
  undo are covered by 217 automated tests that pass, using generated test pictures and generated CR3
  files.
- **No real R7 file has been through it yet.** The CR3 reader follows the published layout of the
  format and Canon's camera-detail fields as documented by ExifTool, and works on generated CR3 files.
  If a CR3 shows "Can't read" or a focus-bracketed set isn't grouped as a stack, a sample file would
  pin it down.
- **The Windows window itself has not been run.** It compiles for Windows without warnings, but
  nobody has clicked through it yet.
- The sharpness thresholds are tuned on test pictures; if the app calls your keepers soft or your
  soft frames sharp, the two numbers to adjust in Settings are **Sharp single shot score** and
  **Blurry score**.

## Building from source

The source is in three projects: `src/MacroCull.Core` (reading, analysis,
grouping, sidecars, file operations), `src/MacroCull.App` (the Windows Forms app) and
`tests/MacroCull.Core.Tests` (MSTest + Moq).

```
dotnet test tests/MacroCull.Core.Tests
dotnet publish src/MacroCull.App -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
```

That makes the small build. For the standalone one, change it to `-p:SelfContained=true` and add
`-p:EnableCompressionInSingleFile=true`.

Needs the .NET 10 SDK. Image decoding uses [SkiaSharp](https://github.com/mono/SkiaSharp) (MIT licence).
