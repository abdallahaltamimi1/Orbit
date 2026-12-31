using System.Globalization;
using System.Net.Mail;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Actions;

/// <summary>
/// The details of one action while it is prepared. An action calls <see cref="Pick"/>, <see cref="Text"/> and so on. Each call declares a field, reads what the person
/// gave for it and checks it. A choice can only be one of the options the action passes in, and those come from the person's own records: a word that fits none of
/// them, or an id that somebody typed into the browser, is refused in the same way.
/// </summary>
/// <param name="values">What was given: words of the question, or what the card sent. A choice that was found is written back as its id.</param>
/// <param name="kept">What the action itself remembers, such as the number of an uploaded file. The browser can neither read nor change it.</param>
/// <param name="question">The question, when no model has read it. A label that stands in it fills the field.</param>
/// <param name="pagePath">The open page. An option whose id is in its address is chosen first.</param>
public sealed class ActionForm(ActionPerson person, IDictionary<string, string> values, IDictionary<string, string> kept, Guid key, DateTimeOffset now, string? question = null, string? pagePath = null)
{
    private const string Separator = "\n";
    private readonly List<ActionField> _fields = [];
    private readonly List<ActionFact> _facts = [];
    private readonly List<string> _problems = [], _notices = [];
    private readonly List<ChatLink> _links = [];

    public ActionPerson Person => person;
    public Guid UserId => person.UserId;
    public IDictionary<string, string> Kept => kept;
    /// <summary>The number of this action. The same action sent twice carries the same number.</summary>
    public Guid Key => key;
    public DateTimeOffset Now => now;
    public IReadOnlyList<ActionField> Fields => _fields;
    public IReadOnlyList<ActionFact> Facts => _facts;
    public IReadOnlyList<string> Problems => _problems;
    public IReadOnlyList<string> Notices => _notices;
    public IReadOnlyList<ChatLink> Links => _links;
    /// <summary>True when the action cannot continue, whatever is filled in.</summary>
    public bool Blocked { get; private set; }
    public bool Ready => !Blocked && _problems.Count == 0 && _fields.All(f => f.Problem is null && (!f.Required || f.Shown.Length > 0));
    /// <summary>What an action found while it filled the form, for its own use when it runs.</summary>
    public object? Found { get; set; }

    public void Fact(string label, string value) => _facts.Add(new(label, value));
    public void Problem(string text) => _problems.Add(text);
    public void Notice(string text) => _notices.Add(text);
    public void Link(ChatLink? link) { if (link is not null) _links.Add(link); }
    public void Block(string text, params ChatLink?[] links)
    {
        Blocked = true;
        _problems.Add(text);
        _links.AddRange(links.OfType<ChatLink>());
    }

    public string this[string name] => _fields.FirstOrDefault(f => f.Name == name)?.Value ?? "";
    public string Shown(string name) => _fields.FirstOrDefault(f => f.Name == name)?.Shown ?? "";
    public Guid Id(string name) => Guid.TryParse(this[name], out var id) ? id : Guid.Empty;
    public string[] Many(string name) => this[name].Split(Separator, StringSplitOptions.RemoveEmptyEntries);
    /// <summary>The words that were given for a value, before a field is declared for it.</summary>
    public string Said(string name) => Given(name);
    public void Put(string name, string value) => values[name] = value;
    public Guid[] Ids(string name) => Many(name).Select(Guid.Parse).ToArray();

    // ---- Fields ----------------------------------------------------------------------------------------------------------------------------------

    /// <summary>One of the options. The only option there is needs no question.</summary>
    /// <param name="tidy">Turns the words into the way the options are written, for example "التاسع أ" into "9 A".</param>
    public ActionOption? Pick(string name, string label, IReadOnlyList<ActionOption> options, bool required = true, string? preset = null, string? hint = null, Func<string, string>? tidy = null)
    {
        var given = GivenChoice(name, options);
        var chosen = given.Length > 0 ? Match(given, options) ?? (tidy is null ? null : Match(tidy(given), options))
            : options.FirstOrDefault(o => pagePath is not null && Guid.TryParse(o.Value, out _) && pagePath.Contains(o.Value, StringComparison.OrdinalIgnoreCase))
              ?? InQuestion(options) ?? (required && options.Count == 1 ? options[0] : null) ?? options.FirstOrDefault(o => o.Value == preset);
        if (chosen is not null) values[name] = chosen.Value;
        _fields.Add(new(name, label, ActionFieldKind.Choice, required, chosen?.Value ?? "", chosen?.Label ?? "", options, hint, given.Length > 0 && chosen is null ? NotFound(given) : null, 0));
        return chosen;
    }

    /// <summary>One or more of the options. The question may name them together: "A and B".</summary>
    public IReadOnlyList<ActionOption> PickMany(string name, string label, IReadOnlyList<ActionOption> options, bool required = true, bool all = false, string? hint = null, Func<string, string>? tidy = null)
    {
        var given = GivenChoice(name, options);
        // One word can stand for several options: "everyone".
        if (given.Length > 0 && tidy?.Invoke(given) is { } several && several.Contains(Separator)) given = several;
        var chosen = new List<ActionOption>();
        string? problem = null;
        if (given.Length == 0) chosen.AddRange(all || required && options.Count == 1 ? options : question is null ? [] : options.Where(o => InQuestion([o]) is not null));
        else
            // "Newton and motion" may be the name of one option; "A and B" are two.
            foreach (var part in !given.Contains(Separator) && Match(given, options) is not null ? [given] : Parts(given))
            {
                if ((Match(part, options) ?? (tidy is null ? null : Match(tidy(part), options))) is { } match) { if (!chosen.Contains(match)) chosen.Add(match); }
                else problem = NotFound(part);
            }
        if (chosen.Count > 0 && problem is null) values[name] = string.Join(Separator, chosen.Select(o => o.Value));
        _fields.Add(new(name, label, ActionFieldKind.Choices, required, string.Join(Separator, chosen.Select(o => o.Value)), string.Join(Say("، ", ", "), chosen.Select(o => o.Label)), options, hint, problem, 0));
        return chosen;
    }

    public string Text(string name, string label, int max, bool required = true, string? preset = null, string? hint = null, int min = 1) => Write(name, label, ActionFieldKind.Text, max, required, preset, hint, min);
    public string LongText(string name, string label, int max, bool required = true, string? hint = null) => Write(name, label, ActionFieldKind.Long, max, required, null, hint, 1);

    private string Write(string name, string label, string kind, int max, bool required, string? preset, string? hint, int min, Func<string, string?>? check = null)
    {
        var text = Given(name);
        if (text.Length == 0) text = preset ?? "";
        var problem = text.Length == 0 ? null : text.Length > max ? Say($"أكثر من {max} حرفًا.", $"More than {max} characters.") : text.Length < min ? Say($"أقل من {min} أحرف.", $"Fewer than {min} characters.") : check?.Invoke(text);
        _fields.Add(new(name, label, kind, required, text, text, [], hint, problem, max));
        return text;
    }

    public string Email(string name, string label, string? hint = null)
    {
        // "e-mail x@y.z" is what a model may return for an address.
        if (Given(name).Split(' ') is { Length: > 1 } words && words.Where(w => w.Contains('@')).ToList() is [var one]) values[name] = one;
        return Write(name, label, ActionFieldKind.Email, 256, true, null, hint, 3,
        text => MailAddress.TryCreate(text, out var address) && address.Address == text && address.Host.Contains('.') ? null : Say("هذا ليس بريدًا إلكترونيًا صالحًا.", "This is not a valid e-mail address."));
    }

    /// <summary>A web address. The page behind the action checks which services it accepts.</summary>
    public string Url(string name, string label, string? hint, Func<string, bool> accepts)
    {
        if (Given(name).Split(' ') is { Length: > 1 } words && words.Where(w => w.StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList() is [var one]) values[name] = one;
        return Write(name, label, ActionFieldKind.Link, 1000, true, null, hint, 8,
        text => accepts(text) ? null : Say("الرابط غير مقبول. " + hint, "This link is not accepted. " + hint));
    }

    public int? Number(string name, string label, int min, int max, int? preset = null, string? hint = null)
    {
        var given = Given(name);
        var digits = new string(given.Select(c => char.IsDigit(c) ? (char)('0' + char.GetNumericValue(c)) : ' ').ToArray()).Trim();
        int? number = given.Length == 0 ? preset : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var read) ? read : null;
        var problem = given.Length > 0 && number is null || number < min || number > max ? Say($"اكتب رقمًا من {min} إلى {max}.", $"Enter a number from {min} to {max}.") : null;
        var text = number?.ToString(CultureInfo.InvariantCulture) ?? given;
        _fields.Add(new(name, label, ActionFieldKind.Number, true, text, text, [], hint ?? $"{min} - {max}", problem, max));
        return problem is null ? number : null;
    }

    /// <summary>A moment in the time of Amman that has not passed. The value is the text of a date and time field.</summary>
    public string When(string name, string label, bool required = true, DateTimeOffset? after = null, string? hint = null)
    {
        var given = Given(name).Replace(' ', 'T');
        if (given.Length > 16) given = given[..16];
        var problem = given.Length == 0 ? null : !AmmanTime.TryRead(given, out var time) ? Say("اختر تاريخًا ووقتًا صالحين.", "Choose a valid date and time.")
            : time <= now ? Say("هذا الوقت مضى.", "This time has passed.") : time > now.AddYears(1) ? Say("اختر موعدًا خلال سنة.", "Choose a time within a year.")
            : after is { } first && time <= first ? Say("يجب أن يكون بعد وقت النشر.", "It must be after the publication time.") : null;
        if (given.Length > 0) values[name] = given;
        _fields.Add(new(name, label, ActionFieldKind.Time, required, given, problem is null && given.Length > 0 ? Moment(given) : given, [], hint, problem, 0));
        return problem is null ? given : "";
    }

    /// <summary>A place for a file. The file itself goes to the action and is never part of the form.</summary>
    public void File(string name, string label, string? received, string hint) =>
        _fields.Add(new(name, label, ActionFieldKind.File, true, received is null ? "" : "1", received ?? "", [], hint, null, 0));

    /// <summary>"Now", "at a time" or "keep as a draft", with the time when it is needed. Returns the operation and the time.</summary>
    public (string Way, string At) Publication(bool draft = true)
    {
        var options = new List<ActionOption> { new("now", Say("الآن", "Now"), "now|immediately|publish|حالا|فورا|هسا"), new("later", Say("في موعد محدد", "At a set time"), "schedule|scheduled|later|جدول|لاحقا") };
        if (draft) options.Add(new("draft", Say("حفظ كمسودة", "Keep as a draft"), "draft|مسودة"));
        if (Given("publish").Length == 0 && Given("publishAt").Length > 0) values["publish"] = "later";
        var way = Pick("publish", Say("النشر", "Publication"), options, preset: "now")?.Value ?? "now";
        return (way, way == "later" ? When("publishAt", Say("وقت النشر", "Publication time")) : "");
    }

    public static string Moment(string local) => DateTime.TryParseExact(local, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
        ? time.ToString(Say("dddd d MMMM yyyy، h:mm tt", "dddd d MMMM yyyy, h:mm tt"), CultureInfo.GetCultureInfo(Say("ar-JO", "en-GB"))) : local;

    // ---- Words ------------------------------------------------------------------------------------------------------------------------------------

    private string Given(string name) => values.TryGetValue(name, out var value) ? value.Trim() : "";
    /// <summary>An id that is not one of the options says nothing: another choice made it impossible, or somebody typed it. It counts as not given.</summary>
    private string GivenChoice(string name, IReadOnlyList<ActionOption> options)
    {
        var given = string.Join(Separator, Given(name).Split(Separator).Where(part => !Guid.TryParse(part, out _) || options.Any(o => o.Value.Equals(part, StringComparison.OrdinalIgnoreCase))));
        values[name] = given;
        return given;
    }

    private static string NotFound(string words) => Say($"لم أستطع تحديد «{Short(words)}» ضمن ما هو متاح لك. اختر من القائمة.", $"I could not tell which one \"{Short(words)}\" is among what you can choose. Pick from the list.");
    private static string Short(string words) => words.Length > 60 ? words[..60] + "…" : words;
    private static IEnumerable<string> Parts(string words) => System.Text.RegularExpressions.Regex.Split(words, @"[\n,،;/+&]|\s+و\s*|\s+and\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        .Select(p => p.Trim()).Where(p => p.Length > 0);

    private ActionOption? InQuestion(IReadOnlyList<ActionOption> options)
    {
        if (string.IsNullOrWhiteSpace(question)) return null;
        var words = new ChatWords(question);
        var found = options.Where(o => Names(o).Any(n => RecordArgs.Key(n).Length > 1 && words.Has([n + " "]))).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private static IEnumerable<string> Names(ActionOption option) => (option.Also ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Prepend(option.Label);

    /// <summary>The one option the words mean: its id, its name, another name of it, or a part that fits no other option.</summary>
    internal static ActionOption? Match(string words, IReadOnlyList<ActionOption> options)
    {
        if (options.FirstOrDefault(o => o.Value.Equals(words, StringComparison.OrdinalIgnoreCase)) is { } byValue) return byValue;
        // "لأحمد" is one word: without its first letter it may be a name.
        foreach (var candidate in words.Length > 3 && words[0] is 'ل' or 'ب' or 'و' ? [words, words[1..]] : new[] { words })
        {
            var key = RecordArgs.Key(candidate);
            if (key.Length == 0) continue;
            var named = options.Where(o => Names(o).Any(n => RecordArgs.Key(n) == key)).ToList();
            if (named.Count == 1) return named[0];
            if (named.Count > 1) return null;
            if (RecordArgs.Resolve(candidate, options, o => o.Label).Match is { } byLabel) return byLabel;
            if (RecordArgs.Resolve(candidate, options, o => o.Label + " " + o.Also?.Replace('|', ' ')).Match is { } byOther) return byOther;
        }
        return null;
    }
}
