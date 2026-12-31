using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

namespace Orbit.Web.Ai.Video;

/// <summary>
/// Where finished videos live: one folder per video id, outside wwwroot (a video is only ever served after an owner check). Work in
/// progress is written to a separate work folder and moved into place in one step, so a half-written video is never visible.
/// </summary>
public sealed class VideoStorage(IWebHostEnvironment environment, IOptions<VideoOptions> options)
{
    public string Root
    {
        get
        {
            var path = Path.GetFullPath(string.IsNullOrWhiteSpace(options.Value.OutputDirectory)
                ? Path.Combine(environment.ContentRootPath, "App_Data", "ai-videos") : options.Value.OutputDirectory);
            var publicRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot")));
            if (path.Equals(publicRoot, StringComparison.OrdinalIgnoreCase) || path.StartsWith(publicRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Videos must be stored outside wwwroot.");
            return path;
        }
    }

    public string Folder(Guid videoId) => Path.Combine(Root, videoId.ToString("N"));
    public string VideoPath(Guid videoId) => Path.Combine(Folder(videoId), "lesson.mp4");
    public string CaptionsPath(Guid videoId) => Path.Combine(Folder(videoId), "captions.vtt");
    public string WorkFolder(Guid videoId) => Path.Combine(Root, "_work", videoId.ToString("N"));
    public bool Exists(Guid videoId) => File.Exists(VideoPath(videoId)) && File.Exists(CaptionsPath(videoId));

    public void Delete(Guid videoId)
    {
        if (Directory.Exists(Folder(videoId))) Directory.Delete(Folder(videoId), recursive: true);
        if (Directory.Exists(WorkFolder(videoId))) Directory.Delete(WorkFolder(videoId), recursive: true);
    }
}

/// <summary>Runs FFmpeg / FFprobe as child processes: arguments as a list (never a shell command line), stopped when cancelled.</summary>
public sealed class FfmpegTool(IOptions<VideoOptions> options)
{
    public sealed record Run(int ExitCode, string ErrorTail);

    public Task<Run> FfmpegAsync(IEnumerable<string> arguments, string workFolder, Action<string>? onOutputLine, CancellationToken ct) =>
        RunAsync(options.Value.FfmpegPath, arguments, workFolder, onOutputLine, ct);

    /// <summary>The duration (seconds) and stream types of a media file, or null when it cannot be read.</summary>
    public async Task<(double Seconds, IReadOnlyList<string> Streams)?> ProbeAsync(string file, CancellationToken ct)
    {
        var output = new StringBuilder();
        var run = await RunAsync(options.Value.FfprobePath,
            ["-v", "error", "-show_entries", "format=duration:stream=codec_type", "-of", "json", file], Path.GetDirectoryName(file)!, line => output.AppendLine(line), ct);
        if (run.ExitCode != 0) return null;
        using var json = JsonDocument.Parse(output.ToString());
        var seconds = double.Parse(json.RootElement.GetProperty("format").GetProperty("duration").GetString() ?? "0", CultureInfo.InvariantCulture);
        var streams = json.RootElement.TryGetProperty("streams", out var list)
            ? list.EnumerateArray().Select(s => s.GetProperty("codec_type").GetString() ?? "").ToList() : [];
        return (seconds, streams);
    }

    private static async Task<Run> RunAsync(string executable, IEnumerable<string> arguments, string workFolder, Action<string>? onOutputLine, CancellationToken ct)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workFolder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg could not be started.");
        using var stop = ct.Register(() => { try { process.Kill(entireProcessTree: true); } catch { } });
        var errors = new Queue<string>();
        var errorTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line)
            {
                errors.Enqueue(line);
                if (errors.Count > 20) errors.Dequeue();
            }
        }, CancellationToken.None);
        while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line) onOutputLine?.Invoke(line);
        await process.WaitForExitAsync(CancellationToken.None);
        await errorTask;
        ct.ThrowIfCancellationRequested();
        return new Run(process.ExitCode, string.Join('\n', errors));
    }
}

/// <summary>The end of one rendering: success ("Ok", or "Silent" when made without narration), or a short outcome code for the job ("NarrationUnavailable", "RenderFailed", ...).</summary>
public sealed record VideoRenderResult(bool Succeeded, string Outcome, double Seconds = 0);

/// <summary>
/// Turns a <see cref="VideoScript"/> into a finished video:
///   1. narration: one WAV per scene from the local voice of the lesson's language;
///   2. timing: each scene lasts as long as its narration (plus a short lead-in and pause);
///   3. composition: the ASS script (animated text, equations, diagrams) and the WebVTT captions;
///   4. one FFmpeg run: a theme-coloured background with the ASS script drawn on it, the narration joined scene by scene, the captions as a
///      subtitle track, H.264/AAC in an MP4 that starts playing before it has fully downloaded;
///   5. a check with FFprobe (length, video, audio and subtitle streams), then the files move into place in one step.
/// </summary>
public sealed class LessonVideoRenderer(ISpeechSynthesizer speech, FfmpegTool ffmpeg, VideoStorage storage, IOptions<VideoOptions> options,
    ILogger<LessonVideoRenderer> log)
{
    private const int SampleRate = 44100;

    public async Task<VideoRenderResult> RenderAsync(Guid videoId, VideoScript script, IAiJobProgress progress, CancellationToken ct)
    {
        var settings = options.Value;
        if (script.Scenes.Count == 0) return new(false, "EmptyLesson");
        var speak = speech.CanSpeak(script.Language);
        if (!speak && !settings.AllowSilentVideo) return new(false, "NarrationUnavailable");

        var work = storage.WorkFolder(videoId);
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        var output = Path.Combine(work, "out");
        Directory.CreateDirectory(output);
        try
        {
            // 1-2. Narration and timing.
            var seconds = new List<double?>();
            for (var i = 0; i < script.Scenes.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                await progress.ReportAsync(10 + 45 * i / script.Scenes.Count, "Narration", ct);
                if (!speak) { seconds.Add(null); continue; }
                var wav = Path.Combine(work, $"scene-{i:00}.wav");
                try { await speech.SynthesizeAsync(script.Scenes[i].Narration, script.Language, wav, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The reason goes to the server log; the job reports a clear, safe code.
                    log.LogWarning(ex, "Narration failed for video {VideoId}, scene {Scene}.", videoId, i + 1);
                    return new(false, "NarrationFailed");
                }
                var probe = await ffmpeg.ProbeAsync(wav, ct);
                if (probe is not { Seconds: > 0 }) return new(false, "NarrationFailed");
                seconds.Add(probe.Value.Seconds);
            }
            var timings = VideoComposer.Timings(script, seconds);
            var total = timings[^1].Start + timings[^1].Duration;

            // 3. Composition. UTF-8 without a byte-order mark: both libass and WebVTT readers expect plain UTF-8.
            var utf8 = new UTF8Encoding(false);
            await File.WriteAllTextAsync(Path.Combine(work, "video.ass"), VideoComposer.Ass(script, timings, settings.Width, settings.Height, settings.FontName, narrated: speak), utf8, ct);
            await File.WriteAllTextAsync(Path.Combine(output, "captions.vtt"), VideoComposer.Captions(script, timings), utf8, ct);

            // 4. One FFmpeg run.
            await progress.ReportAsync(60, "Rendering", ct);
            var lastReported = 60;
            var run = await ffmpeg.FfmpegAsync(Arguments(script, timings, total, speak), work, line =>
            {
                // "-progress pipe:1" writes "out_time_us=..." lines: the share of the video already encoded.
                if (!line.StartsWith("out_time_us=", StringComparison.Ordinal) || !long.TryParse(line[12..], out var micros)) return;
                var percent = 60 + (int)(35 * Math.Clamp(micros / 1e6 / total, 0, 1));
                if (percent >= lastReported + 5) { lastReported = percent; _ = progress.ReportAsync(percent, "Rendering", CancellationToken.None); }
            }, ct);
            if (run.ExitCode != 0)
            {
                log.LogWarning("FFmpeg failed for video {VideoId} with exit code {Code}: {Errors}", videoId, run.ExitCode, run.ErrorTail);
                return new(false, "RenderFailed");
            }

            // 5. Check, then move into place.
            await progress.ReportAsync(96, "Checking", ct);
            var result = await ffmpeg.ProbeAsync(Path.Combine(output, "lesson.mp4"), ct);
            if (result is not { } probed || Math.Abs(probed.Seconds - total) > 1.5 ||
                !probed.Streams.Contains("video") || !probed.Streams.Contains("audio") || !probed.Streams.Contains("subtitle"))
            {
                log.LogWarning("Video {VideoId} failed its check: {Probe}", videoId, result);
                return new(false, "RenderFailed");
            }
            Directory.CreateDirectory(storage.Root);
            Directory.Move(output, storage.Folder(videoId));
            // "Silent": a captioned video made without narration (no voice for the language, AllowSilentVideo on). The job keeps this
            // outcome, so every list can say the video has no audio.
            return new(true, speak ? "Ok" : "Silent", probed.Seconds);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) { log.LogWarning(ex, "Video work folder {VideoId} could not be removed.", videoId); }
        }
    }

    /// <summary>The FFmpeg arguments: inputs (background, narration or silence per scene, captions), the filter graph and the encoding.</summary>
    private List<string> Arguments(VideoScript script, IReadOnlyList<SceneTiming> timings, double total, bool speak)
    {
        var settings = options.Value;
        var inv = CultureInfo.InvariantCulture;
        var args = new List<string> { "-y", "-hide_banner", "-nostats", "-progress", "pipe:1",
            "-f", "lavfi", "-i", $"color=c=0x{OrbitDeckTheme.BgLight}:s={settings.Width}x{settings.Height}:r=30:d={total.ToString("0.###", inv)}" };
        for (var i = 0; i < timings.Count; i++)
        {
            if (speak) args.AddRange(["-i", $"scene-{i:00}.wav"]);
            else args.AddRange(["-f", "lavfi", "-t", timings[i].Duration.ToString("0.###", inv), "-i", $"anullsrc=r={SampleRate}:cl=mono"]);
        }
        var captionsInput = timings.Count + 1;
        args.AddRange(["-i", Path.Combine("out", "captions.vtt")]);

        // Each scene's sound starts after the short lead-in and is padded or cut to exactly the scene's length, then all are joined.
        var graph = new StringBuilder();
        var lead = (int)(0.35 * 1000);
        for (var i = 0; i < timings.Count; i++)
            graph.Append($"[{i + 1}:a]aresample={SampleRate},aformat=sample_fmts=fltp:channel_layouts=mono,adelay={lead}:all=1,apad,atrim=0:{timings[i].Duration.ToString("0.###", inv)}[a{i}];");
        graph.Append(string.Concat(Enumerable.Range(0, timings.Count).Select(i => $"[a{i}]"))).Append($"concat=n={timings.Count}:v=0:a=1[aud];");
        var fonts = string.IsNullOrWhiteSpace(settings.FontsDirectory) ? "" : $":fontsdir='{FilterPath(settings.FontsDirectory)}'";
        graph.Append($"[0:v]ass=filename=video.ass{fonts}[vid]");

        args.AddRange(["-filter_complex", graph.ToString(), "-map", "[vid]", "-map", "[aud]", "-map", $"{captionsInput}:s",
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "128k", "-c:s", "mov_text", "-metadata:s:s:0", $"language={(script.Language == "ar" ? "ara" : "eng")}",
            "-movflags", "+faststart", "-t", total.ToString("0.###", inv), Path.Combine("out", "lesson.mp4")]);
        return args;
    }

    /// <summary>A path inside an FFmpeg filter: forward slashes, and the drive colon escaped ("C\:/fonts").</summary>
    private static string FilterPath(string path) => Path.GetFullPath(path).Replace('\\', '/').Replace(":", "\\:").Replace("'", "");
}
