using System.Globalization;

namespace Orbit.Web.Controllers;

// Only the exercise crosses the wire. Accepted answers and the teaching note stay here until judgement.
internal sealed record QuestExercise(string Type, string[] Q, string? Expr = null, string[]? Options = null,
    string? Picture = null, string? Say = null, string[]? Pieces = null, string[]? Equations = null,
    int Count = 0, int Remove = 0, string? Fallback = null, string? Repeat = null, string? Tip = null);
internal sealed record QuestCard(QuestExercise Exercise, string[] Answers, string[] Why)
{
    public bool IsArithmetic => Exercise.Type is "count" or "number" or "missing" or "match" ||
        Exercise.Type == "mc" && Exercise.Expr != null;

    public bool SameAs(QuestCard other) => Exercise.Type == other.Exercise.Type && Exercise.Expr == other.Exercise.Expr &&
        Exercise.Say == other.Exercise.Say && Answers.SequenceEqual(other.Answers) &&
        (Exercise.Equations ?? []).SequenceEqual(other.Exercise.Equations ?? []);

    private static string Normalize(string text)
    {
        var clean = text.Trim().TrimEnd('.', '!', '?').Replace('’', '\'').ToLowerInvariant();
        return string.Join(' ', clean.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public bool Accepts(string value) => Answers.Any(a => Normalize(a) == Normalize(value));
}

internal static class QuestDeck
{
    public static readonly string[][] Paths = [["numbers", "addsub", "muldiv", "mixed"], ["listening", "writing", "speaking"]];
    public static string Key(string region, int mission) => $"quest-{region}-{mission}";

    public static bool Unlocked(string region, int mission, IReadOnlySet<string> earned)
    {
        var path = Paths.FirstOrDefault(p => p.Contains(region));
        if (path == null || mission is < 0 or > 3) return false;
        if (earned.Contains(Key(region, mission))) return true;
        int position = Array.IndexOf(path, region) * 4 + mission;
        return Enumerable.Range(0, position).All(i => earned.Contains(Key(path[i / 4], i % 4)));
    }

    public static QuestCard[] Create(string region, int mission, Random random)
    {
        if (Paths[1].Contains(region)) return English(region, mission, random);
        var ops = region switch
        {
            "muldiv" => "×÷", "mixed" => "+−×÷", _ => "+−"
        };
        // Rotate both the extra question and the mechanic attached to each operation.
        var types = new[] { "mc", "missing", "number", "match", "number" };
        random.Shuffle(types);
        var cards = new List<QuestCard>();
        for (int i = 0; i < types.Length; i++)
        {
            char op = ops[(i + mission) % ops.Length];
            var type = region == "numbers" && mission < 2 && i == 0 ? "count" : types[i];
            cards.Add(Arithmetic(op, type, region, mission, random));
        }
        return cards.ToArray();
    }

    private static QuestCard Arithmetic(char op, string type, string region, int mission, Random rng)
    {
        int limit = region switch { "numbers" => 5 + mission * 4, "addsub" => 20 + mission * 25, _ => 100 + mission * 100 };
        int factor = region == "mixed" ? 12 : 3 + mission * 3;
        string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        (int a, int b, int result) Draw()
        {
            int a = rng.Next(1, limit + 1), b = rng.Next(1, limit + 1);
            int x = rng.Next(1, factor + 1), y = rng.Next(1, 13);
            return op switch
            {
                '+' => (a, b, a + b),
                '−' => (Math.Max(a,b), Math.Min(a,b), Math.Abs(a-b)),
                '×' => (x, y, x*y),
                '÷' => (x*y, x, y),
                _ => throw new ArgumentOutOfRangeException(nameof(op))
            };
        }

        var (a, b, result) = Draw();
        string expression = $"{a} {op} {b}";
        string proof = op switch
        {
            '÷' => $"{b} × {result} = {a}", '×' => $"{result} ÷ {a} = {b}",
            '−' => $"{result} + {b} = {a}", _ => $"{result} − {b} = {a}"
        };
        string[] why = [$"{expression} = {result} · تحقّق بالعكس: {proof}", $"{expression} = {result} · Check in reverse: {proof}"];
        if (type == "match")
        {
            // Consecutive operands guarantee distinct results even for the smallest table.
            int firstOperand = rng.Next(1, op is '×' or '÷' ? 11 : limit - 1);
            var pairs = Enumerable.Range(firstOperand, 3).Select(i => op switch
            {
                '÷' => ($"{b * i} ÷ {b}", N(i)),
                '×' => ($"{a} × {i}", N(a * i)),
                '−' => ($"{b + i} − {b}", N(i)),
                _ => ($"{b} + {i}", N(b + i))
            }).ToArray();
            rng.Shuffle(pairs);
            var answers = pairs.Select(p => p.Item2).ToArray();
            var options = answers.ToArray();
            rng.Shuffle(options);
            if (options.SequenceEqual(answers)) Array.Reverse(options);
            string key = string.Join(" · ", pairs.Select(p => $"{p.Item1} = {p.Item2}"));
            return new(new(type, ["صل كل عملية بناتجها", "Pair each equation with its result"],
                Options: options, Equations: pairs.Select(p => p.Item1).ToArray()), [string.Join(',', answers)], [key, key]);
        }
        if (type == "missing")
            return new(new(type, ["ما العدد المفقود؟", "Find the missing number"], $"{a} {op} ? = {result}"), [N(b)], why);

        string[]? choices = null;
        if (type == "mc")
        {
            int first = Math.Max(0, result - rng.Next(4));
            choices = Enumerable.Range(first, 4).Select(N).ToArray();
            rng.Shuffle(choices);
        }
        bool count = type == "count";
        string[] prompt = count ? ["المس النجوم المتبقية لعدّها", "Tap the remaining stars to count them"] :
            type == "mc" ? ["اختر الناتج", "Choose the result"] : ["اكتب الناتج", "Enter the result"];
        return new(new(type, prompt, expression + " = ?", choices,
            Count: count ? op == '+' ? result : a : 0, Remove: count && op == '−' ? b : 0), [N(result)], why);
    }

    // Each scene links a picture, a sentence and a two-person conversation. The visual clue
    // provides a playable alternative when the device has no English voice.
    private sealed record Scene(string Picture, string Clue, string Sentence, string Gap, string Word,
        string Arabic, string Alternative, string Chat, string Question, string ArabicQuestion,
        string Reading, string[] Choices, string Tip);

    private static readonly Scene[] Scenes =
    [
        new("sun", "It gives us daylight.", "The sun is warm", "The sun is ___", "warm", "الشمس دافئة",
            "The sun feels warm", "Is it cold outside? No, it is warm. Let's go to the park.",
            "Where will they go?", "إلى أين سيذهبان؟", "They want to play outside in a green space.",
            ["the park", "the library", "the kitchen"], "Keep the last sound in warm."),
        new("fish", "It swims underwater.", "I see a blue fish", "I see a blue ___", "fish", "أرى سمكة زرقاء",
            "I can see a blue fish", "Do you see the red fish? No, I see a blue one near the rocks.",
            "What colour is the fish near the rocks?", "ما لون السمكة قرب الصخور؟", "The fish by the rocks is the colour of a clear sky.",
            ["blue", "red", "green"], "Listen for the soft sh at the end of fish."),
        new("tree", "It has a trunk and leaves.", "We sit under the tree", "We sit ___ the tree", "under", "نجلس تحت الشجرة",
            "We are sitting under the tree", "Where can we eat our lunch? Let's sit under the tree. It is cooler there.",
            "Why sit under the tree?", "لماذا يجلسان تحت الشجرة؟", "It is hot. They want shade for their lunch.",
            ["It is cooler", "It is raining", "It is dark"], "Say under the tree together as one phrase."),
        new("moon", "It orbits the Earth.", "We can see the moon tonight", "We can see the ___ tonight", "moon", "يمكننا رؤية القمر الليلة",
            "We are able to see the moon tonight", "Can we see the moon now? The sky is cloudy. Try again after dinner.",
            "When should they look again?", "متى ينظران مجدداً؟", "They will finish their evening meal first.",
            ["after dinner", "before lunch", "tomorrow morning"], "Stretch the oo sound in moon.")
    ];

    private static QuestCard[] English(string region, int mission, Random rng)
    {
        var s = Scenes[mission];
        var other = Scenes[(mission + 1) % Scenes.Length];
        string[] Mix(string[] values)
        {
            var copy = values.ToArray();
            rng.Shuffle(copy);
            if (copy.SequenceEqual(values)) Array.Reverse(copy);
            return copy;
        }
        QuestCard Picture(Scene item, bool listen) => listen
            ? new(new("mc", ["استمع واختر الصورة", "Listen and choose the picture"],
                Options: Mix(Scenes.Select(x => "img:" + x.Picture).ToArray()), Say: item.Picture, Fallback: item.Clue),
                ["img:" + item.Picture], [item.Picture + " · " + item.Clue, item.Picture + " · " + item.Clue])
            : new(new("write", ["اكتب اسم الصورة بالإنجليزية", "Name the picture in English"], Picture: item.Picture),
                [item.Picture, "a " + item.Picture, "the " + item.Picture], [item.Picture, item.Picture]);
        QuestCard Order(Scene item) => new(new("order", ["رتّب الكلمات لتكوين جملة", "Build the sentence"],
            Pieces: Mix(item.Sentence.Split(' '))), [item.Sentence], [item.Sentence, item.Sentence]);
        QuestCard Dictate(Scene item) => new(new("write", ["استمع واكتب الجملة", "Type what you hear"],
            Say: item.Sentence, Fallback: item.Arabic), [item.Sentence], [item.Sentence, item.Sentence]);
        QuestCard Chat(Scene item) => new(new("mc", [item.ArabicQuestion, item.Question],
            Options: Mix(item.Choices), Say: item.Chat, Fallback: item.Reading), [item.Choices[0]], [item.Chat, item.Chat]);
        QuestCard Translate(Scene item) => new(new("write", ["ترجم إلى الإنجليزية", "Translate into English"], item.Arabic),
            [item.Sentence, item.Alternative], [item.Sentence + " / " + item.Alternative, item.Sentence + " / " + item.Alternative]);
        var letters = new QuestCard(new("write", ["اكتب الحرف الناقص", "Type the missing letter"],
            s.Picture.Remove(1, 1).Insert(1, "＿"), Picture: s.Picture), [s.Picture[1].ToString(), s.Picture], [s.Picture, s.Picture]);
        var gap = new QuestCard(new("write", ["اكتب الكلمة الناقصة", "Fill in the missing word"], s.Gap, Picture: s.Picture, Fallback: s.Arabic),
            [s.Word, s.Sentence], [s.Sentence, s.Sentence]);
        if (region == "listening") return [Picture(s,true), Picture(other,true), Order(s), Dictate(s), Chat(s)];
        if (region == "writing") return [Picture(s,false), letters, gap, Order(s), Translate(s)];

        // The microphone is an optional rehearsal. Only the accompanying language task counts.
        QuestCard[] tasks = [letters, gap, Order(s), Dictate(s), Chat(s)];
        string[] models = [s.Picture, s.Word, s.Sentence, s.Sentence, s.Chat.Split('?')[0] + "?"];
        return tasks.Select((card, i) => card with
        {
            Exercise = card.Exercise with { Repeat = models[i], Tip = i == 2 ? s.Tip : null }
        }).ToArray();
    }
}
