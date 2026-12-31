using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Routing;

/// <summary>Recognize a request to travel separately from a question about a page.
/// Only an exact, unique destination may cause a move. No URLs are parsed from messages.</summary>
/// <param name="Explicit">True for a verb that can only mean travelling ("take me to"). False for a verb that has another meaning too: "ادخل"
/// is "go into" (ادخل جدولي) and also "enter" (أدخل علامة الطالب). Such a message is a move only when it names a page.</param>
public sealed record PageRequest(string Target, bool Open, bool Explicit)
{
    private static readonly string[] Location =
        ["where can i find", "where do i find", "where is", "where are", "where", "how do i get to", "how can i access", "how do i access", "where can i see",
         "وين بقدر الاقي", "وين الاقي صفحه", "وين بلاقي", "وين الاقي", "وين موجود", "وين", "اين اجد", "اين", "كيف اوصل", "كيف اروح"];
    private static readonly string[] Commands =
        ["can you take me to", "could you take me to", "could you open", "can you open", "take me to", "go to", "navigate to", "bring me to",
         "show me", "open", "visit", "وديني", "ودني", "خذني", "وصلني", "ودوني", "افتحلي", "افتح لي", "افتح", "دخلني",
         "ورجيني", "فرجيني", "وريني صفحه", "وريني", "انقلني", "انتقل", "اذهب", "اعرض لي", "روح", "بدي اروح", "بدي افتح", "بدي ادخل",
         "get me to", "افتحي لي", "افتحيلي", "افتحي", "تفتحلي", "تفتح لي", "توديني", "تاخذني", "خدني", "توصلني", "تنقلني", "تدخلني", "دخليني", "روحي", "اذهبي", "انتقلي"];
    // Verbs that also mean something else, so they count only together with the name of a page.
    private static readonly string[] AlsoCommands =
        ["ادخلني", "ادخلي", "ادخل", "تدخل", "ندخل", "خش", "خشي", "فوتني", "فوتي", "فوت", "افوت", "تفتح", "اروح", "توجه", "حولني",
         "enter", "access", "get into", "go into", "launch", "head to", "jump to", "switch to", "bring up", "let me see"];
    // What people say in front of the verb. It never changes what the message means.
    private static readonly string[] Politeness =
        ["لو سمحت", "اذا سمحت", "من فضلك", "ممكن", "بتقدر", "بقدر", "فيك", "يلا", "طيب", "please", "can you", "could you", "i want to", "i need to", "i would like to", "lets", "ok"];
    // "Open it": the page the conversation was just about.
    private static readonly string[] OpenIt = ["افتحها", "افتحيها", "افتحهالي", "افتحلي اياها", "افتح لي اياها", "تفتحها", "take me there"];
    private static readonly string[] Endings = [" please", " now", " لو سمحت", " اذا سمحت", " من فضلك", " located", " هلا", " هلق", " الان", " الحين", " بسرعه"];

    public static PageRequest? Read(string text, bool visitor = false)
    {
        var address = text.IndexOfAny(['/', '\\', ':', '%', '@', '#', '=']) >= 0 || text.Any(char.IsControl);
        var phrase = ChatWords.Clean(text);
        foreach (var end in Endings)
            if (phrase.EndsWith(end, StringComparison.Ordinal)) phrase = phrase[..^end.Length];

        // The verb may follow a few polite words: "طيب ممكن تفتحلي جدولي".
        var (where, command, also) = Verb(ref phrase);
        for (var i = 0; i < 3 && !where && !command && !also && Strip(ref phrase, Politeness); i++) (where, command, also) = Verb(ref phrase);
        if (!where && !command && !also && !visitor) return OpenIt.Contains(phrase) ? new("it", true, true) : null;
        if (address) return (command || also) && !visitor ? new("", false, true) : null;
        if (visitor) Strip(ref phrase, ["بدي اعرف", "بدي اشوف", "بدي", "اريد", "i would like to", "i want to", "i need to"]);
        Strip(ref phrase, ["علي", "ع", "الي", "ل", "to"]);
        if (phrase.StartsWith("عال", StringComparison.Ordinal) || phrase.StartsWith("بال", StringComparison.Ordinal)) phrase = phrase[1..];
        else if (phrase.StartsWith("لل", StringComparison.Ordinal)) phrase = "ال" + phrase[2..];   // "للقنوات" is "ل" + "القنوات"
        Strip(ref phrase, ["صفحه", "لصفحه", "عصفحه", "the", "page"]);
        if (phrase.EndsWith(" page", StringComparison.Ordinal)) phrase = phrase[..^5];
        if (phrase.Length == 0) return null;
        return new(phrase, !where, command);
    }

    private static (bool Where, bool Command, bool Also) Verb(ref string phrase)
    {
        if (Strip(ref phrase, Location)) return (true, false, false);
        if (Strip(ref phrase, Commands)) return (false, true, false);
        return (false, false, Strip(ref phrase, AlsoCommands));
    }

    private static bool Strip(ref string phrase, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (!phrase.StartsWith(prefix + " ", StringComparison.Ordinal)) continue;
            phrase = phrase[(prefix.Length + 1)..];
            return true;
        }
        return false;
    }
}
