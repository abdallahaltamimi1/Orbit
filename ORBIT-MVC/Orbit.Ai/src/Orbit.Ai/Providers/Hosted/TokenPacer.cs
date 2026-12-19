using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Orbit.Ai.Providers.Hosted;

/// <summary>
/// G2: tokens-per-minute pacing for a hosted provider. Free tiers limit tokens per minute (Groq free: 8K TPM for gpt-oss-120b), and one ORBIT
/// lesson call is about 4-5K tokens, so request spacing alone still produced 429s (Step 6 live run). Before a call, the pacer estimates the
/// call's tokens (prompt characters / 3 + the output budget) and waits until:
///   - the provider's own last report allows it: x-ratelimit-remaining-tokens below the estimate means wait until x-ratelimit-reset-tokens;
///   - the configured budget allows it: tokens recorded in the last 60 s plus the estimate must not exceed TokensPerMinute.
/// After a call, the real usage (prompt + completion tokens, else the estimate) and the headers are recorded. One pacer per provider name,
/// shared by all instances. A wait longer than the caller's remaining time is not slept: the call fails fast as rate-limited instead.
/// </summary>
public sealed partial class TokenPacer(int tokensPerMinute, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _lock = new();
    private readonly Queue<(DateTimeOffset At, int Tokens)> _used = new();
    private int? _remaining;
    private DateTimeOffset _resetAt;
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static readonly ConcurrentDictionary<string, TokenPacer> Shared = new();
    public static TokenPacer For(string provider, int tokensPerMinute) => Shared.GetOrAdd(provider, _ => new TokenPacer(tokensPerMinute));

    /// <summary>A rough, conservative token estimate for a call (Arabic and English average about 3 characters per token or more).</summary>
    public static int Estimate(int promptChars, int outputBudget) => promptChars / 3 + 1 + Math.Max(0, outputBudget);

    /// <summary>How long to wait before a call of <paramref name="estimate"/> tokens may start (zero when it may start now).</summary>
    public TimeSpan WaitFor(int estimate)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            var wait = TimeSpan.Zero;
            if (_remaining is { } remaining && remaining < estimate && _resetAt > now) wait = _resetAt - now;
            if (tokensPerMinute > 0)
            {
                while (_used.Count > 0 && now - _used.Peek().At >= Minute) _used.Dequeue();
                var used = _used.Sum(u => u.Tokens);
                if (used + estimate > tokensPerMinute && _used.Count > 0)
                {
                    // Wait until enough of the oldest calls leave the window (or the window is empty, for a call larger than the budget).
                    var free = used;
                    foreach (var (at, tokens) in _used)
                    {
                        free -= tokens;
                        var until = at + Minute - now;
                        if (free + estimate <= tokensPerMinute || free == 0) { if (until > wait) wait = until; break; }
                    }
                }
            }
            return wait;
        }
    }

    /// <summary>Records a finished call: tokens used and the provider's rate-limit headers (when present).</summary>
    public void Record(int tokens, string? remainingTokens, string? resetTokens)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            _used.Enqueue((now, Math.Max(0, tokens)));
            if (int.TryParse(remainingTokens, NumberStyles.Integer, CultureInfo.InvariantCulture, out var remaining)) _remaining = remaining;
            if (ParseDuration(resetTokens) is { } reset) _resetAt = now + reset;
        }
    }

    [GeneratedRegex(@"^(?:(?<h>\d+(?:\.\d+)?)h)?(?:(?<m>\d+(?:\.\d+)?)m(?!s))?(?:(?<s>\d+(?:\.\d+)?)s)?(?:(?<ms>\d+(?:\.\d+)?)ms)?$")]
    private static partial Regex DurationRx();

    /// <summary>Groq's reset format: "7.66s", "2m59.56s", "1h2m3s", "120ms". Null when absent or unreadable.</summary>
    public static TimeSpan? ParseDuration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var m = DurationRx().Match(value.Trim());
        if (!m.Success || m.Length == 0) return null;
        double Part(string name) => m.Groups[name].Success ? double.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        return TimeSpan.FromHours(Part("h")) + TimeSpan.FromMinutes(Part("m")) + TimeSpan.FromSeconds(Part("s")) + TimeSpan.FromMilliseconds(Part("ms"));
    }
}
