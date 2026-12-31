namespace Orbit.Web.Ai.Video;

/// <summary>
/// Settings for educational video generation ("Orbit:Ai:Video"). Off by default: rendering is CPU-heavy and narration needs a voice
/// installed on the server, so a deployment opts in explicitly. Paths are plain file paths; no secret ever belongs here.
/// </summary>
public sealed class VideoOptions
{
    public const string SectionName = "Orbit:Ai:Video";
    /// <summary>Master switch for video jobs (also needs the AI master switch and the teacher/student feature switch).</summary>
    public bool Enabled { get; set; }
    /// <summary>FFmpeg and FFprobe executables: a full path, or a name found on PATH.</summary>
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string FfprobePath { get; set; } = "ffprobe";
    /// <summary>Where finished videos are kept. Empty means App_Data/ai-videos. Never inside wwwroot (videos are served only after an owner check).</summary>
    public string? OutputDirectory { get; set; }
    /// <summary>A font with Arabic and Latin letters. Windows has Arial; on Linux install e.g. Noto Naskh Arabic and set FontsDirectory.</summary>
    public string FontName { get; set; } = "Arial";
    public string? FontsDirectory { get; set; }
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    /// <summary>Upper bounds that keep one video small: scenes per video and narration length per scene.</summary>
    public int MaxScenes { get; set; } = 24;
    public int MaxNarrationChars { get; set; } = 1200;
    /// <summary>Without a voice for the lesson's language the job fails (NarrationUnavailable) unless silent, captioned video is allowed.</summary>
    public bool AllowSilentVideo { get; set; }
    /// <summary>One voice per lesson language ("ar", "en").</summary>
    public Dictionary<string, VoiceOptions> Voices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// A local text-to-speech voice. Engines: "sapi" (Windows desktop voices, by name) and "piper" (the open-source local neural TTS:
/// an executable and a voice model file). Both run on the server; no text leaves the machine.
/// </summary>
public sealed class VoiceOptions
{
    public string Engine { get; set; } = "";
    /// <summary>sapi: the installed voice name, e.g. "Microsoft Zira Desktop".</summary>
    public string? VoiceName { get; set; }
    /// <summary>piper: the piper executable and the .onnx voice model.</summary>
    public string? ExecutablePath { get; set; }
    public string? ModelPath { get; set; }
    /// <summary>piper: speaking speed (phoneme length; below 1 is faster). Each voice is tuned to a natural educational pace.</summary>
    public double LengthScale { get; set; } = 1.0;
    /// <summary>piper: pause after each sentence, in seconds.</summary>
    public double SentenceSilence { get; set; } = 0.3;
    /// <summary>
    /// True only after the voice's licence was checked and allows commercial use. A voice that is not cleared works in Development and test
    /// environments for evaluation, and is refused everywhere else (fail closed), so an evaluation-only voice cannot reach production.
    /// </summary>
    public bool ClearedForCommercialUse { get; set; }
    /// <summary>Where the licence was checked and what it says (documentation for the next reviewer).</summary>
    public string? LicenseNote { get; set; }
}
