# Helix icons

- `helix-color.svg`: a ribbon wound five half turns round an upright helix, seen side on: two orange-to-pink-to-violet-to-blue front faces and three darker reverse faces, shaded deepest at their middles. It starts at the top right and ends at the bottom left on reverse faces.
- `helix-black.svg`: black ribbon in a single ink, with 5.5-unit gaps between the front and reverse faces, for printing.
- `helix-white.svg`: white ribbon with the same gaps.

- `helix-title-light.svg`, `helix-title-dark.svg`: the color icon at 64 pixels beside "Helix" in dark or light ink, for the top of the README on light and dark backgrounds. The letters are outlines from [Inter](https://github.com/rsms/inter) 4.1 Bold (SIL Open Font License), with its kerning, at a 44-pixel cap height that is centred vertically on the icon.

The three icons use a transparent 256 x 256 viewBox; the ribbon fills the square inside a 10-unit margin and is the same turned 180 degrees, so it is centred. They contain vector paths only, plus gradients in the color version. Use black on light backgrounds and white on dark backgrounds.

The script also draws `samples/HelloWorld/app.ico` from the color version: PNG images at 16, 20, 24, 32, 40, 48, 64 and 256 pixels, written by its own encoder because GDI+'s PNGs are nearly twice the size. The icon is embedded in every app built from the template, so keep it small. `scripts/sync-template.ps1` copies it to the template. It also writes `icon.png`, the 128-pixel image the NuGet packages show. `-Check` compares only the SVGs.

Regenerate or check the SVGs from the repository root, using PowerShell without additional dependencies:

```powershell
./assets/branding/generate-icons.ps1
./assets/branding/generate-icons.ps1 -Check
```
