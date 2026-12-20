# Lesson video: setup, voices and licences

Lesson videos are made in the background by the AI Job service (`TeacherLessonVideo`, `StudentLessonVideo`) from lessons that already exist. The narration reads only the lesson's own verified text. Code: `Orbit.Web/Ai/Video`.

## Requirements on the server

- **FFmpeg and FFprobe** with libass, HarfBuzz and FriBidi (Arabic shaping). Checked with FFmpeg 9.1 "full build" on Windows.
- **A font with Arabic and Latin letters.** Windows: Arial. Linux: install an Arabic font (for example Noto Naskh Arabic) and set `FontsDirectory`.
- **A local voice per lesson language.** Engines: `piper` (Windows, Linux, macOS) and `sapi` (Windows desktop voices). No narration text leaves the server.

## Configuration (`Orbit:Ai:Video`)

Video is off by default. Paths are per machine: put them in environment variables or user secrets, never in a committed settings file.

```json
"Orbit": { "Ai": { "Video": {
  "Enabled": true,
  "FfmpegPath": "ffmpeg", "FfprobePath": "ffprobe",
  "OutputDirectory": "",            // empty = App_Data/ai-videos (never under wwwroot)
  "FontName": "Arial",
  "AllowSilentVideo": false,
  "Voices": {
    "en": { "Engine": "piper", "ExecutablePath": "<tools>/piper/piper.exe", "ModelPath": "<tools>/voices/en_US-ljspeech-medium.onnx",
            "LengthScale": 1.1, "SentenceSilence": 0.35, "ClearedForCommercialUse": true,
            "LicenseNote": "LJ Speech, public domain (model card)" },
    "ar": { "Engine": "piper", "ExecutablePath": "<tools>/piper/piper.exe", "ModelPath": "<tools>/voices/ar_JO-kareem-low.onnx",
            "LengthScale": 0.75, "SentenceSilence": 0.35, "ClearedForCommercialUse": false,
            "LicenseNote": "Evaluation only: model card says 'See URL'; the dataset repository has no licence" }
  }
} } }
```

Environment-variable form: `Orbit__Ai__Video__Voices__ar__ModelPath=...` (double underscore for each level).

`ClearedForCommercialUse = false` voices work only in the Development and AreaMigrationTest environments; anywhere else they are refused and the job ends with `NarrationUnavailable`. Set it to `true` only after the licence has been checked.

## Licences checked (2026-12-20)

| Component | Licence | Commercial use |
|---|---|---|
| Piper 2023.11.14-2 (archived rhasspy/piper, `piper_windows_amd64.zip`) | MIT. Bundles espeak-ng (GPL-3.0) and Microsoft ONNX Runtime (MIT). | Running it on ORBIT's own server as a separate process is fine. Shipping it to customers (on-premises installs) brings GPL-3.0 obligations for espeak-ng. The maintained successor (OHF-Voice/piper1-gpl) is GPL-3.0. |
| en_US-ljspeech-medium | Public domain (LJ Speech) | Yes |
| en_GB-cori-medium (not installed) | CC BY 4.0 (NVIDIA Hi-Fi TTS) | Yes, with attribution |
| en_US-lessac (not installed) | Blizzard 2013 Lessac licence | Avoid (research terms) |
| ar_JO-kareem-low / -medium (the only Arabic Piper voice) | None found: model card "See URL"; `github.com/AliMokhammad/arabicttstrain` has no licence file | **Not cleared**: evaluation only |

## Tuning (measured on an i7-1165G7, 4 cores, CPU only)

| Voice | LengthScale | Words per minute |
|---|---|---|
| ar_JO-kareem-low | 1.0 / 0.75 (chosen) / 0.6 | 82 / about 95 / 112 |
| en_US-ljspeech-medium | 1.0 / 1.1 (chosen) / 1.2 | 159 / 152 / 140 |

`ar_JO-kareem-medium` does not load in Piper 2023.11.14-2 (its config maps multi-character phonemes such as "aɪ"); use `-low`.

## Known limitation: Arabic diacritization

Piper diacritizes Arabic with its built-in libtashkeel model and replaces any diacritics supplied in the text, so ORBIT cannot correct individual words. On the sample lesson about 18% of words got a wrong vowel, mostly physics terms and units (كُتْلَة, مِتْر, كِيلُوغْرَام, مُحَصِّلَة). Options for production Arabic narration: an engine that accepts phoneme input or a pronunciation lexicon (then add an ORBIT science lexicon), or a hosted neural voice with SSML lexicon support (needs approval: narration text would leave the server, and it is paid).

## Adding another engine

Add one class behind `ISpeechSynthesizer` (`Ai/Video/SpeechSynthesis.cs`) and one `Engine` name; the script, composer, renderer, jobs and authorization stay unchanged.
