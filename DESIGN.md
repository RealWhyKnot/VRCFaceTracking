# Design

## Direction

A Windows-settings look on Avalonia and FluentAvalonia. Calm, dense enough to scan, nothing that needs explaining. Dark is the default, light is supported.

## Tokens

Defined in src/VRCFaceTracking/Styles/Shared.axaml and Styles/Tracking.axaml. Use the resources, never literals.

| Token | Value |
|---|---|
| Font | Inter |
| FontSizePageTitle | 20 |
| FontSizeBody | 14 |
| FontSizeCaption | 12 |
| ControlHeight | 32 |
| RowMinHeight | 40 |
| PageMaxWidth | 1100 |
| CardPadding | 16,14 |
| DisabledOpacity | 0.5 |
| Card radius | 6 |
| Chip and input radius | 4 |

Measured theme colours (dark / light):

| Role | Dark | Light |
|---|---|---|
| Window | #202020 | #F3F3F3 |
| Card fill | #0FFFFFFF | #B3FFFFFF |
| Card stroke | #12FFFFFF | #0F000000 |
| Divider | #15FFFFFF | #0F000000 |
| Text | #FFFFFF | #E4000000 |
| Dim text | #C5FFFFFF | #9E000000 |
| Success chip | #6CCB5F on #393D1B | #0F7B0F on #DFF6DD |
| Critical | #FF99A4 | #C42B1C |

Accent comes from the system accent brush.

## Card anatomy

1. A semibold title at size 14 sits on the left, with a short description at size 12 when needed. A switch controls one feature. A chevron opens independent choices without changing tracking.
2. The control sits on the right edge of a row at least 40 high. Control height is 32.
3. Turning an option on shows its indented controls directly below it.
4. Short semibold captions at size 12 separate sections when the labels need context.
5. Every setting is visible. Tuning values with one right answer are fixed in code and get no row.

Disabled controls dim once. A group with active choices starts open and can be collapsed without pausing those choices.

## Status chips

| State | Meaning |
|---|---|
| Paused | The master switch pauses the selected adjustments |
| N on | The group has N selected adjustments |
| Learning N% | Calibration has under a minute of movement for most active expressions |
| Ready | Calibration has learned most active expressions or a fill-in is ready |
| Filling in | A fill-in recently added motion |
| Waiting for avatar | Avatar parameters are unavailable |
| No matching gaps | The avatar has no gaps the selected fill-ins can address |

An off switch needs no extra label. A correction shows "Working now" when it changes output, then the time of its last change. "Standing by" means it has not changed output yet. Quiet mouth reports missing voice data or a muted microphone.

## Page rules

- The title sits inside the shared max-width container.
- "Adjust tracking" pauses all adjustments while preserving the selected options.
- A live strip compares raw and adjusted values for eight channels. A single timer updates preview at about 16 Hz and status at about 2 Hz while the page is visible. When an eye alignment correction is on, the corresponding meter shows the difference between the eyes.
- The cards are Calibration, Smoothing, Eyes, Mouth, Fill-ins, Auto-fixes and Expression ranges, in that order. Opening a group never changes output. The first selection in an inactive group enables only that option.
- Each mutation declares its settings. Undeclared settings go under Other, just before Expression ranges.
- Sliders snap to their step. Number fields clamp values and reject invalid input. Range sliders keep a minimum gap and never cross.
- Expression ranges opens the first edited group, shows the changed count per group and offers reset actions only for changed values.
- Calibration has a strength and a reset. It always learns, keeps peaks for hours of use and applies one gain to both sides of the face, so a smile keeps its shape.
- A new setting needs a real trade-off that people choose differently. Otherwise pick the best value.
- The page scrolls vertically and fits at 900×600 without horizontal clipping.

## Home

- Title "Home", then Tracking sources, Camera streams, modules, OSC status and the current avatar.
- The Tracking sources card has an activity chip (Tracking, No new data, No tracking data) and one row each for Eyes and Mouth and expression showing the module that supplies the signal.
- The avatar card shows the avatar name, its tracking mode, the total number of parameters and the subset that accept tracking data. The ID is available on hover. Show a waiting label until the first complete response. A valid empty avatar shows zero.
- Only the fill-in card pauses for VRChat face tracking. Home and Tracking show whether data is arriving.
- Two modules offering the same signal is normal. The second name appears as a neutral line ("Also provided by X"). It never uses error or warning colour.
- Ownership and activity refresh on one UI timer at about 2 Hz, only while Home is visible.
- Under the Tracking card description sits one neutral line, "Detected: Baballonia, Steam Frame". It is hidden when none are running. Detection reads running process names only and never starts anything.
- The Camera streams card appears only when a module is sending camera images. Home turns the image stream on while it is open and off when you leave.
- The card shows one frame per live stream in a wrapping grid, gap 16 on both axes, at most 6 streams. Frame height is 180. Width follows the stream's aspect ratio, clamped to 120..320, default 240.
- Each frame has a title above it (camera-title) and its resolution and rate below it (tracking-row-state).
- Cameras start blurred with a "Camera hidden" cue. The Blur/Show cameras button in the card header toggles it. Leaving Home blurs them again and clears freeze.
- Center guides and Freeze frame are switches below the grid, in the same rows as other cards. Center guides draw a cross over the frame. Freeze frame holds the last image.
- Recenter and Recalibrate sit under a frame, left aligned, wrapping inside the frame width. They only appear when that stream reports the matching control.
- A stream that stops sending for 5 seconds disappears. With no streams the card is hidden.
- Supported pixel formats are Rgba8888, Bgra8888, Gray8 and Jpeg. Bad data shows the cover, never an error.
- The Modules heading and list are hidden when no modules are installed.

## Module registry and output

- Show a badge only for installed modules, updates and pending restarts. Keep details beside the list. Offer local modules a folder link in place of registry data.
- Show a clear search action when the filter has no matches and a retry action when the registry is unavailable.
- Wrap log messages at the window edge. Preview up to three lines and show the complete selectable message on selection. Keep the newest entry in view until the reader scrolls up.

## Settings

- Appearance holds the theme selector in its header.
- VRChat connection groups the send address and both ports in one row. Values commit on Enter or loss of focus. Invalid entries show an inline message and leave the last valid setting in effect. Ports accept 1 to 65535.
- External tracker input defaults to off. Enabling it shows the listening status, packet rate and input port. The port must be distinct from both VRChat ports and only listens on loopback.
- External input fills only shapes and eye fields that no loaded module drives. An input that stops updating for one second returns to neutral. The gap report, fill-ins and freeze detection account for external input.
- Startup pairs the SteamVR launch and exit options. If SteamVR is offline the launch row explains how to change it. Update controls appear only on builds with an update channel. The card hides when neither feature is available.
- Developer reveals logging and repair tools. Forced logging is shown as a status. The default folder needs no reset button.
- Repair tools start locked. Locking them releases a temporary output override set here. Data resets require confirmation. Undo stays visible for a pending app reset even after the tools are locked.
- About shows version, source, license, privacy policy and a collapsible contributors list.

## Copy

- Sentence case, American English, no em dashes, no exclamation marks, descriptions 10 words or fewer.
