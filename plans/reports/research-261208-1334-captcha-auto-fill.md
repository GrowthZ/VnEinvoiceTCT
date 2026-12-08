# Research: accurate CAPTCHA auto-fill

Date: 2026-12-08. Trigger: Huvisoft "extension tự giải captcha" (huvisoft.com/extension-tu-giai-captcha/).

## Huvisoft extension (vendor page only)

- Free Chromium extension. Fills the CAPTCHA box on hoadondientu, dichvucong, thuedientu and tracuunnt (login and lookup). It does not click login.
- The page does not say how it solves (local or server) and gives no accuracy figure.

## hoadondientu.gdt.gov.vn: exact solve, no OCR

`GET /api/captcha` returns `{key, content}`; `content` is an SVG (200x40):

- Noise: 2 paths `stroke=... fill="none"` (one cubic curve each). Ignore them.
- Characters: 6 paths with `fill="#111".."#444"`, one per character, in random x order.
- Each glyph's outline has a **fixed command sequence** (M/L/Q/Z letters, 74–248 commands). Only the coordinates are translated. The same character gives the same sequence in every CAPTCHA.
- Charset seen: 30 symbols `2-9` + `A-Z` minus `I L O U` (no `0 1`). 360 glyphs from 60 samples gave exactly 30 unique sequences.

Algorithm:

1. Parse `<path>` elements; drop those with `fill="none"`.
2. Key = the path `d` with everything but letters removed.
3. Look the key up in a 30-entry table; sort characters by the `M` x coordinate.

Validation: table built from 60 samples, labels read from a rendered grid of the 30 glyphs. On 40 new samples: 40/40 solved, 0 unknown keys. Not yet checked against the portal itself (a lookup or login accepting the code).

Risk: if the portal changes font or generator, keys stop matching. Then fall back to the current Tesseract path and log "unknown glyph" so the table can be refreshed. Unknown key = no auto-fill, never a guess.

## dichvucong.gdt.gov.vn: PNG, needs a model

`/tthc/login/getCaptcha` and `/tthc/getCaptcha`: PNG 150x38, 4–5 lowercase letters and digits, light noise (sample: `ewn4d`). Not solvable by lookup. Options: tune Tesseract (lowercase whitelist, denoise), or train a small CNN/CTC (ONNX) on labelled samples. Needs a labelled set; measure accuracy before turning auto-fill on.

## Fit with the app

- Replace OCR for HĐĐT login and the per-10-day cash-register (máy tính tiền) lookup CAPTCHA with `SvgCaptchaSolver` (pure C#, no native deps). Keeps `ICaptchaOcrService` shape; confidence 1.0 on full match.
- Current UX (prefill, user presses Enter) stays as it is. Auto-submit would change the rule in MVP.md ("Không tự động vượt CAPTCHA"): product decision.
- Scratch artifacts (samples, scripts): session scratchpad, not committed.
