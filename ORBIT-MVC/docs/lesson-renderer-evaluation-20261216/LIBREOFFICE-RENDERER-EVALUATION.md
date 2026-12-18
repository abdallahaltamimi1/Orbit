# LibreOffice pagination evaluation for the Ministry lesson template

**Decision: FAIL for production integration in the current template/export format.** LibreOffice matched Microsoft Word's page count for all 16 frozen Windows fixtures, including the two-page English overflow, but visual comparison found incorrect punctuation placement in English sentences inside RTL template cells. A matching page count alone does not satisfy the rendering-accuracy gate. No production pagination service was added.

## Environment and provenance

- LibreOffice **26.8.3.1** (build `861effc5289d539f15c4c18d1ba8579ffd78728b`), Windows x86-64 official MSI from `download.documentfoundation.org`, administratively extracted to `C:\Users\user\AppData\Local\Temp\orbit-libreoffice-eval-20261216\LibreOffice-extracted`. This is local evaluation only, not an ORBIT or production dependency.
- MSI SHA-256 matched the official `.sha256` file: `0E6918C273EABBDBBD800EE0DACBBF130A14C13C2E4CEC861B06DD59E015BF94`.
- Development machine: Intel Core i7-1165G7, 8 logical processors, 15.7 GB RAM. Windows fonts Arial, Calibri, and Traditional Arabic were available. Linux and containers were **not tested**.
- All fixtures are copies under the temporary evaluation folder. Microsoft Word 365 repaginated the same 16 DOCX files and produced reference PDFs. LibreOffice used `--headless --convert-to pdf` and a separate `UserInstallation` profile for conversion groups. No application, database, AI model, template, or source file was changed.

## Word versus LibreOffice

Every PDF measured **841.89 × 595.304 pt, landscape A4**. Page-count results are in `page-matrix.csv`.

| Fixture group | Cases | Word | LibreOffice | Visual finding |
| --- | ---: | --- | --- | --- |
| Blank and short, Arabic and English | 4 | One page | One page | Borders, fields, signatures visible. English punctuation issue where text is in RTL cells. |
| Typical physics, two lessons in both languages | 4 | One page | One page | Arabic readable; English sentence-ending punctuation can lead the next line. |
| Dense Arabic and English | 2 | One page | One page | Content visible; English punctuation issue persists. |
| Long Arabic and exceptionally long English | 2 | One / two pages | One / two pages | Known English overflow detected; signature on page two in both renderers. |
| Empty and teacher-entered reflection, both languages | 2 | One page | One page | Reflection and signatures visible. Teacher text remains on the same page. |
| Scientific notation and symbols, both languages | 2 | One page | One page | `E = 2.5 × 10³ J` and `2.5 kJ` visible; English period moves to line start in LibreOffice. |

**16/16 page counts matched.** The Arabic samples kept right-to-left glyph flow; the English words remained readable, but punctuation order was visibly wrong. In the side-by-side PNGs, Word is on the left and LibreOffice on the right. See `candidate-en-physics1-side-by-side.png`, `candidate-en-dense-side-by-side.png`, and `candidate-en-symbols-side-by-side.png`. The Arabic comparison is `candidate-ar-physics1-side-by-side.png`. Tables and borders are continuous in inspected images; their vertical placement differs modestly with text wrapping. The known overflow's LibreOffice second page contains the signature and no lesson body (`candidate-en-long-libre-page2.png`). No clipping or hidden body text was observed in the inspected fixtures.

PDF font records in the typical fixtures list Traditional Arabic Bold and Arial in both renderers; Calibri appears in the English fixture. No substitution of those named fonts was observed on this Windows machine. This does not establish the same result on Linux.

## Local performance and reliability

Figures below are **local measurements**, not production capacity estimates. Each parallel request had its own profile and output directory. Peak memory and CPU were sampled from `soffice.bin` processes and are approximate. Raw measurements are in `latency.csv` and `concurrency.csv`.

| Conversion | Wall time | Result |
| --- | ---: | --- |
| Fresh profile, one Arabic DOCX | 9.437 s | PDF produced |
| Reused profile, one Arabic DOCX | 4.652 s | PDF produced |
| One concurrent request | 9.696 s | 1/1 PDFs; peak observed 441 MB |
| Two concurrent requests | 11.881 s | 2/2 PDFs; peak observed 885 MB |
| Five concurrent requests | 18.658 s | 5/5 PDFs; peak observed 2,214 MB |
| Ten concurrent requests | 32.565 s | 10/10 PDFs; peak observed 4,336 MB |

No interference or missing output was observed at 1, 2, 5, or 10 requests. A one-millisecond timeout was detected; the two processes associated with that isolated profile were stopped, no PDF was produced, and no process remained. A subsequent valid conversion after a malformed-input attempt succeeded. **Failure caveat:** LibreOffice returned exit code 0 and produced a PDF for both a plain-text `.docx` and a zero-byte `.docx`. Therefore exit code and PDF existence alone cannot validate input or output; a future service must validate DOCX structure before conversion and verify PDF page/content properties afterward.

The evaluation's recursive temporary-profile cleanup command was rejected by automatic approval review as blocked by policy. The timeout test profile remains under the named temporary evaluation directory. No cleanup guarantee was established by this run.

## Deployment and licensing

LibreOffice provides Windows and Linux packages and headless PDF export. The project is available under MPL 2.0. A service deployment would need a pinned version, writable isolated profiles, sandboxed process permissions, document size limits, timeouts, process-tree termination, bounded concurrency, output validation, and lifecycle cleanup. The measured ten-way run consumed over 4 GB observed working set on this laptop; server capacity requires separate benchmarking.

The Ministry template uses Traditional Arabic, Arial, and Calibri. The tested Windows installation provides them. Microsoft states that copying Windows-supplied fonts to a server is generally not permitted; Linux/container deployment requires an independently licensed equivalent and a new Word-versus-LibreOffice visual baseline. Do not copy fonts from this Windows installation into a Linux image.

Sources: https://www.libreoffice.org/download/ ; https://help.libreoffice.org/latest/en-US/text/shared/guide/pdf_params.html ; https://help.libreoffice.org/latest/ta/text/shared/guide/start_parameters.html ; https://www.libreoffice.org/licenses/ ; https://learn.microsoft.com/typography/fonts/font-faq

## Recommended next evaluation

Do **not** integrate LibreOffice as the production pagination oracle yet. First, on disposable fixture copies only, test whether explicit LTR paragraph/run direction for English content controls preserves the approved Word layout while eliminating LibreOffice's leading punctuation. Keep the approved template and exporter unchanged during that test. Recompare all 16 fixtures visually, including Arabic and scientific notation. If the discrepancy cannot be resolved without changing the approved template or export format, seek approval before evaluating a different renderer. Linux parity, font licensing, process cleanup, and malformed-document validation would remain separate gates even if Windows visual parity were achieved.
