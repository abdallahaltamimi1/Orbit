using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace Orbit.Web.Ai.Video;

/// <summary>Turns one piece of narration into a WAV file on the server. Implementations never send text off the machine.</summary>
public interface ISpeechSynthesizer
{
    /// <summary>True when a voice is configured for this lesson language.</summary>
    bool CanSpeak(string language);
    Task SynthesizeAsync(string text, string language, string wavPath, CancellationToken ct);
}

/// <summary>
/// Chooses the configured voice for a language (Strategy pattern: each engine is one small class). Adding a new local engine means
/// adding one class here, nothing else in the video pipeline changes.
/// </summary>
/// A hosted (cloud) voice can be added later as one more engine here; it would need the same approvals as hosted AI models, because the
/// narration text would leave the server.
public sealed class ConfiguredSpeechSynthesizer(IOptions<VideoOptions> options, IWebHostEnvironment environment, ILogger<ConfiguredSpeechSynthesizer> log)
    : ISpeechSynthesizer
{
    public bool CanSpeak(string language) => Voice(language) is not null;

    public Task SynthesizeAsync(string text, string language, string wavPath, CancellationToken ct)
    {
        var voice = Voice(language) ?? throw new InvalidOperationException("No voice is configured for this language.");
        return voice.Engine switch
        {
            "sapi" => SapiSpeech.SynthesizeAsync(text, voice.VoiceName!, wavPath, ct),
            "piper" => PiperSpeech.SynthesizeAsync(text, voice, wavPath, log, ct),
            _ => throw new InvalidOperationException("Unknown speech engine.")
        };
    }

    /// <summary>The voice for a language when it is complete and usable on this server, or null.</summary>
    private VoiceOptions? Voice(string language)
    {
        if (!options.Value.Voices.TryGetValue(language, out var voice)) return null;
        // Licence guard: a voice not cleared for commercial use is only for evaluation (Development and the isolated test environment).
        if (!voice.ClearedForCommercialUse && !(environment.IsDevelopment() || environment.IsEnvironment("AreaMigrationTest")))
        {
            log.LogWarning("The {Language} voice is not cleared for commercial use and is not used in the {Environment} environment.",
                language, environment.EnvironmentName);
            return null;
        }
        return voice.Engine switch
        {
            "sapi" when OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(voice.VoiceName) => voice,
            "piper" when File.Exists(voice.ExecutablePath) && File.Exists(voice.ModelPath) => voice,
            _ => null
        };
    }
}

/// <summary>
/// Windows desktop voices through SAPI 5 (COM, already part of Windows: no package or download). Speaking is synchronous in SAPI,
/// so it runs on its own STA thread; cancellation is checked before speaking (one scene's narration is short).
/// </summary>
internal static class SapiSpeech
{
    private const int SpeechStreamCreateForWrite = 3;   // SSFMCreateForWrite
    private const int Format22kHz16BitMono = 22;         // SAFT22kHz16BitMono

    public static Task SynthesizeAsync(string text, string voiceName, string wavPath, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("SAPI voices exist only on Windows.");
        ct.ThrowIfCancellationRequested();
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            try
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("SAPI voices exist only on Windows.");
                Speak(text, voiceName, wavPath);
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "ORBIT SAPI narration" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(ct);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void Speak(string text, string voiceName, string wavPath)
    {
        // Late-bound COM (dynamic): the SAPI types are found by their registered names, no interop assembly is needed.
        dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
        try
        {
            dynamic? chosen = null;
            // A voice is matched by its Name attribute ("Microsoft Zira Desktop"); the description adds the language
            // ("Microsoft Zira Desktop - English (United States)") and is accepted too.
            foreach (dynamic token in voice.GetVoices())
                if (string.Equals((string)token.GetAttribute("Name"), voiceName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals((string)token.GetDescription(), voiceName, StringComparison.OrdinalIgnoreCase)) { chosen = token; break; }
            // Voices added through Windows "Language.TextToSpeech" features (for example Microsoft Naayf, Arabic) are registered only
            // in the OneCore list, which classic SAPI does not enumerate by default; SAPI can still drive them through their token.
            if (chosen is null)
            {
                dynamic oneCore = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpObjectTokenCategory")!)!;
                oneCore.SetId(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices", false);
                foreach (dynamic token in oneCore.EnumerateTokens())
                    if (string.Equals((string)token.GetAttribute("Name"), voiceName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals((string)token.GetDescription(), voiceName, StringComparison.OrdinalIgnoreCase)) { chosen = token; break; }
            }
            if (chosen is null) throw new InvalidOperationException("The configured SAPI voice is not installed.");
            voice.Voice = chosen;
            dynamic format = stream.Format;
            format.Type = Format22kHz16BitMono;
            stream.Format = format;
            stream.Open(wavPath, SpeechStreamCreateForWrite, false);
            voice.AudioOutputStream = stream;
            voice.Speak(text, 0);
        }
        finally
        {
            try { stream.Close(); } catch { /* the file may not have been opened */ }
        }
    }
}

/// <summary>
/// Piper, the open-source local neural text-to-speech engine (voices exist for Jordanian Arabic and for English). It reads the text on
/// standard input and writes a WAV file; the process is stopped when the job is cancelled.
/// </summary>
internal static class PiperSpeech
{
    public static async Task SynthesizeAsync(string text, VoiceOptions voice, string wavPath, ILogger log, CancellationToken ct)
    {
        var start = new ProcessStartInfo(voice.ExecutablePath!)
        {
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false)
        };
        // ArgumentList quotes every value itself: nothing from the lesson text ever becomes part of the command line.
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var argument in new[] { "--model", voice.ModelPath!, "--output_file", wavPath,
                     "--length_scale", voice.LengthScale.ToString("0.###", inv), "--sentence_silence", voice.SentenceSilence.ToString("0.###", inv) })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Piper could not be started.");
        using var stop = ct.Register(() => { try { process.Kill(entireProcessTree: true); } catch { } });
        await process.StandardInput.WriteAsync(text);
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || !File.Exists(wavPath))
        {
            log.LogWarning("Piper failed with exit code {Code}: {Errors}", process.ExitCode, Tail(await errors));
            throw new InvalidOperationException("Narration could not be produced.");
        }
    }

    private static string Tail(string text) => text.Length <= 500 ? text : text[^500..];
}
