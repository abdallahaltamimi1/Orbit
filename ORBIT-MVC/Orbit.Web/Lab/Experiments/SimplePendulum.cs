namespace Orbit.Web.Lab.Experiments;

/// <summary>A ball on a string. A light gate times whole swings; the student may also time them with a stopwatch in the hand.</summary>
public sealed class SimplePendulum : LabExperiment
{
    public override string Id => "pendulum";
    public override LabText Title => new("البندول البسيط", "Simple Pendulum");
    public override LabText Aim => new("اكتشف ما الذي يحدد زمن الذبذبة: الطول أم الكتلة أم الزاوية.", "Find out what sets the time of a swing: the length, the mass or the angle.");
    public override LabText HowTo => new("غيّر طول الخيط وحده وقِس زمن عدة ذبذبات. ثم غيّر الكرة والزاوية لتختبر أثرهما.", "Change only the length and time several swings. Then change the ball and the angle to test their effect.");
    public override IReadOnlyList<LabVariable> Variables =>
    [
        new("length", new("طول الخيط", "Length"), 0.20, 1.20, 0.05, 0.50, "cm", 100),
        new("angle", new("زاوية البداية", "Starting angle"), 5, 60, 5, 10, "°"),
        new("swings", new("عدد الذبذبات", "Number of swings"), 1, 20, 1, 5, "")
    ];
    public override IReadOnlyList<LabChoice> Choices => [new("bob", new("الكرة", "Ball"), [new("brass", new("نحاس 240 g", "Brass 240 g")), new("steel", new("فولاذ 225 g", "Steel 225 g")), new("wood", new("خشب 20 g", "Wood 20 g"))])];
    public override IReadOnlyList<LabColumn> Columns =>
    [
        new("time", new("الزمن الكلي", "Total time"), "s", 3),
        new("hand", new("ساعتك", "Your stopwatch"), "s", 2),
        new("period", new("زمن الذبذبة", "Time of one swing"), "s", 3, 1, true),
        new("square", new("مربع زمن الذبذبة", "Swing time squared"), "s²", 3, 1, true)
    ];
    public override IReadOnlyList<LabGraph> Graphs =>
    [
        new("square", "length", "square", new("مربع زمن الذبذبة مع الطول", "Swing time squared against length"), new("ميل الخط يساوي 4π² مقسومة على تسارع الجاذبية.", "The slope is 4π² divided by the acceleration of gravity."), "s²/m"),
        new("length", "length", "period", new("زمن الذبذبة مع الطول", "Swing time against length"), new("", "")),
        new("angle", "angle", "period", new("زمن الذبذبة مع الزاوية", "Swing time against angle"), new("", ""))
    ];
    public override LabPrediction Prediction => new(new("إذا وضعت كرة أثقل على الخيط نفسه، ماذا يحدث لزمن الذبذبة؟", "If you hang a heavier ball on the same string, what happens to the time of a swing?"),
        [new("longer", new("يصبح أطول", "It gets longer")), new("same", new("يبقى كما هو", "It stays the same")), new("shorter", new("يصبح أقصر", "It gets shorter"))],
        "same", new("زمن ذبذبة البندول البسيط لا يعتمد على الكتلة، بل على الطول وتسارع الجاذبية.", "The time of a swing does not depend on the mass, but on the length and on gravity."));
    public override IReadOnlyList<LabText> Hints =>
    [
        new("قِس زمن عدة ذبذبات واقسم على عددها. لماذا هذا أدق من قياس ذبذبة واحدة؟", "Time several swings and divide by their number. Why is that better than timing one?"),
        new("غيّر الطول وحده أولًا، ثم أعده كما كان وغيّر الكرة وحدها.", "First change only the length. Then put it back and change only the ball."),
        new("قارن طولًا بأربعة أمثاله: كم مرة كبر زمن الذبذبة؟", "Compare a length with four times that length: how many times longer is the swing?")
    ];
    public override IReadOnlyList<LabText> Questions =>
    [
        new("لماذا نستخدم زوايا صغيرة عادة في تجربة البندول؟", "Why do we normally use small angles with a pendulum?"),
        new("لماذا تختلف ساعتك قليلًا عن البوابة الضوئية؟", "Why does your stopwatch differ a little from the light gate?"),
        new("أين تكون سرعة الكرة أكبر: في الطرف أم في الأسفل؟", "Where is the ball fastest: at the end of a swing or at the bottom?")
    ];
    public override LabText Law => new("للزوايا الصغيرة: T = 2π √(L ÷ g). زمن الذبذبة يعتمد على الطول وتسارع الجاذبية ولا يعتمد على الكتلة. عند الزوايا الكبيرة يصبح زمن الذبذبة أطول قليلًا من هذه العلاقة.",
        "For small angles: T = 2π √(L ÷ g). The time of a swing depends on the length and on gravity, not on the mass. At large angles a swing takes a little longer than this formula gives.");
    public override IReadOnlyList<string> Topics => ["بندول", "الحركه التوافقيه", "الحركه الدوريه", "اهتزاز", "ذبذب", "pendulum", "oscillation", "harmonic", "periodic motion"];
    public override bool HandTimed => true;

    protected override void Read(LabSettings s, Dictionary<string, double?> values)
    {
        var swings = s.Number("swings");
        var time = LabPhysics.Reading(LabPhysics.PendulumPeriod(s.Number("length"), s.Number("angle")) * swings, 0.001);
        values["time"] = time;
        values["period"] = time / swings;
        values["square"] = time / swings * (time / swings);
    }

    protected override IEnumerable<LabFinding> Explain(IReadOnlyList<LabRow> rows)
    {
        if (rows.Select(r => r.Settings.Number("length")).Distinct().Count() < 2) yield return Tip("الطول لم يتغير بعد. قصّر الخيط أو أطِله.", "The length has not changed yet. Make the string shorter or longer.");
        var small = rows.Where(r => r.Settings.Number("angle") <= 10).ToList();
        if (small.Count > 0)
        {
            var gravity = small.Average(r => 4 * Math.PI * Math.PI * r.Settings.Number("length") / r["square"]!.Value);
            yield return Result($"من القراءات ذات الزاوية الصغيرة: تسارع الجاذبية {N(gravity, 2)} m/s².", $"From the readings with a small angle: the acceleration of gravity is {N(gravity, 2)} m/s².");
        }
        // The same length and angle with two different balls.
        var pair = rows.SelectMany((a, i) => rows.Skip(i + 1).Select(b => (a, b))).FirstOrDefault(p => p.a.Settings.Choice("bob") != p.b.Settings.Choice("bob") && Same(p, "length") && Same(p, "angle"));
        if (pair.a is not null)
            yield return Result($"القراءتان {pair.a.Number} و{pair.b.Number} بكرتين مختلفتين: زمن الذبذبة {N(pair.a["period"]!.Value, 3)} s و{N(pair.b["period"]!.Value, 3)} s.", $"Readings {pair.a.Number} and {pair.b.Number} used different balls: one swing took {N(pair.a["period"]!.Value, 3)} s and {N(pair.b["period"]!.Value, 3)} s.");
        if (rows.FirstOrDefault(r => r.Settings.Number("angle") >= 30) is { } wide)
        {
            var simple = 2 * Math.PI * Math.Sqrt(wide.Settings.Number("length") / LabPhysics.G);
            yield return Unexpected($"في القراءة {wide.Number} كانت الزاوية {N(wide.Settings.Number("angle"), 0)}°، فزمن الذبذبة {N(wide["period"]!.Value, 3)} s أطول من {N(simple, 3)} s التي تعطيها علاقة الزوايا الصغيرة.",
                $"In reading {wide.Number} the angle was {N(wide.Settings.Number("angle"), 0)}°, so one swing took {N(wide["period"]!.Value, 3)} s, longer than the {N(simple, 3)} s of the small-angle formula.");
        }
        if (rows.LastOrDefault(r => r["hand"] is not null) is { } hand)
            yield return Math.Abs(hand["hand"]!.Value - hand["time"]!.Value) is var gap && gap > hand["period"]!.Value * 0.6
                ? Mistake($"في القراءة {hand.Number} تختلف ساعتك عن البوابة بمقدار {N(gap, 2)} s. ربما أخطأت في عدّ الذبذبات: الذبذبة ذهاب وعودة.", $"In reading {hand.Number} your stopwatch differs from the gate by {N(gap, 2)} s. Perhaps the swings were miscounted: one swing is there and back.")
                : Tip($"في القراءة {hand.Number} تختلف ساعتك عن البوابة بمقدار {N(gap, 2)} s فقط. هذا هو زمن رد فعلك.", $"In reading {hand.Number} your stopwatch differs from the gate by only {N(gap, 2)} s. That is your reaction time.");

        static bool Same((LabRow a, LabRow b) p, string key) => Math.Abs(p.a.Settings.Number(key) - p.b.Settings.Number(key)) < 1e-9;
    }

    // The ball makes no difference here, but a large angle does: only small angles belong on the line.
    protected override IEnumerable<LabRow> Comparable(LabGraph graph, IReadOnlyList<LabRow> rows) => graph.Key == "square" ? rows.Where(r => r.Settings.Number("angle") <= 15) : [];
}
