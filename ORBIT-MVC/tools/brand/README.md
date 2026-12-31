# ORBIT logo

The approved logo is `approved-reference.webp`. `make-svg.cjs` holds its vector form, measured from that picture in the
same 2000 x 666 coordinate space. Do not redraw it, restyle it or edit the generated files by hand.

| Command (from `ORBIT-MVC`) | Result |
|---|---|
| `node tools/brand/make-svg.cjs` | SVG files in `Orbit.Web/wwwroot/brand` |
| `node tools/brand/export.cjs` | PNG sizes, Apple touch icon, `favicon.ico` (also copied to the web root) |
| `node tools/brand/compare.cjs` | How far the vector is from the reference, with overlay pictures |

`export.cjs` and `compare.cjs` need Playwright (set `PLAYWRIGHT` to its folder if it is not installed next to the script) and Microsoft Edge.

| File in `wwwroot/brand` | Use |
|---|---|
| `orbit-logo.svg` | Light surfaces |
| `orbit-logo-dark.svg` | Dark surfaces: light wordmark, and the two darkest ring tones lifted so the ring stays visible |
| `orbit-symbol.svg`, `orbit-symbol-dark.svg` | Symbol only, for the collapsed sidebar and square places |
| `orbit-symbol-small.svg` | 48 px and below: without the hairline highlights |
| `favicon.svg`, `favicon.ico` | Browser tab |
| `png/` | Transparent PNG at fixed sizes |

In pages use the classes from `shared/orbit-brand.css` (`<span class="orbit-logo" role="img" aria-label="ORBIT"></span>`)
instead of linking an image file, so the theme picks the right variant.
