<p align="center"><img src="SDRSnip.png" width="84" alt="SDRSnip"></p>
<h1 align="center">SDRSnip</h1>
<p align="center"><strong>Keep HDR on. Share SDR screenshots.</strong><br>Capture and annotate on Windows 11.</p>
<p align="center"><a href="README.md">繁體中文</a> · <a href="https://github.com/sapertf/SDRSnip/releases/latest/download/SDRSnip.exe"><strong>Download SDRSnip.exe (Windows x64)</strong></a> · <a href="https://github.com/sapertf/SDRSnip/releases">Releases</a> · <a href="https://github.com/sapertf/SDRSnip/issues">Report an issue</a></p>

## One page, three captures

We captured the same Bilibili video list in Chrome with display HDR enabled throughout. The first two shots differ in the Windows Snipping Tool HDR screenshot color correction setting. All three are aligned crops without color edits.

**① Windows Snipping Tool · Correction on**<br>
The white background turns gray and dark areas in the thumbnails get lighter, reducing contrast.

![Correction on, white background appears gray](comparison/video-on.png)

**② Windows Snipping Tool · Correction off**<br>
The two pale buttons blend into the background. Highlights on the pink shirt in the right thumbnail clip to white and the dates below the videos fade.

![Correction off, washed-out thumbnails and missing button backgrounds](comparison/video-off.png)

**③ SDRSnip**<br>
The pale buttons stand out against white. You can see the folds in the pink shirt and read the dates.

![SDRSnip keeps the button backgrounds, fabric detail and dates visible](comparison/video-sdrsnip.png)

<details>
<summary>Sampled colors and a second case without overexposure</summary>

| Video list sample | Correction on | Correction off | SDRSnip |
|---|---|---|---|
| Page | `#DCDCDC` | `#FFFFFF` | `#FFFFFF` |
| Pale button | `#D9DADA` | `#FFFFFF` | `#F6F7F8` |
| Button text | `#60656C` | `#868D96` | `#61666D` |
| Blue button | `#06ABE8` | `#00EDFF` | `#00AEEC` |

On the same PC, our [sample comments page](comparison/comments.html) showed no clipping with correction off. The reply background remained `#F6F7F8` and all eight grayscale samples matched SDRSnip. Results vary by page.

| Correction on | Correction off | SDRSnip |
|---|---|---|
| ![On](comparison/test-on.png) | ![Off](comparison/test-off.png) | ![SDRSnip](comparison/test-sdrsnip.png) |

</details>

## Why SDRSnip?

With HDR enabled, a screenshot pasted into a chat or document can look different from the desktop. SDRSnip reads the SDR reference white level for each HDR display and converts the capture to standard dynamic range. It prioritizes desktop apps, web pages and photos. Highlights in HDR games or video can still exceed the SDR range and lose detail.

## Quick start

1. Run **SDRSnip.exe** on Windows 11 x64. The single executable uses the built-in .NET Framework.
2. Press **Win + Shift + D**, drag to select an area and release to copy. **Esc** cancels.
3. Paste with **Ctrl + V** or click the Windows notification to annotate. If the editor is open, the new capture replaces the old one. Save with **Ctrl + S** first to keep a copy.

![Annotating a chart in SDRSnip](preview.png)

## Editor and shortcuts

| Action | Controls |
|---|---|
| Capture across displays | Drag across screens at their native resolutions. PNG preserves transparent gaps. |
| New capture / copy / save as | Ctrl + N / Ctrl + C / Ctrl + S |
| Undo / redo | Ctrl + Z / Ctrl + Y |
| Move / pen / highlighter / eraser | V / P / H / E |
| Line / rectangle / ellipse / text | L / R / O / T |
| Edit text | Double-click to edit. Choose a font, size, bold or italic. |
| Navigate | Scroll to zoom, middle-drag to pan, right-click for options. Press 0 to fit or F11 for full screen. |

Settings include light and dark themes, automatic copying after edits, launch at sign-in, default save format and JPEG quality. Export PNG, JPEG, BMP, TIFF or GIF.

## Notes

- Screenshots stay in memory unless you save them. SDRSnip does not upload them. Windows clipboard history and sync settings apply.
- Missed the notification? Right-click the tray icon to annotate the latest quick capture for about five minutes.
- To update, exit from the tray and replace the EXE. SHA-256 checksums are available on the release page.
- For color issues, report the display resolution, scaling, HDR state, SDR brightness and viewing app.

This repository currently distributes the executable and documentation. Source code is not included.
