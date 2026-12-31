namespace Orbit.Web.Lab.Experiments;

/// <summary>An electromagnet releases a ball and a contact plate stops the timer. The drag of the air is part of the calculation.</summary>
public sealed class FreeFall : LabExperiment
{
    private static readonly Dictionary<string, (double Mass, double Radius)> Balls = new() { ["steel"] = (0.0640, 0.0125), ["wood"] = (0.0235, 0.0200), ["pingpong"] = (0.0027, 0.0200) };

    public override string Id => "freefall";
    public override LabText Title => new("السقوط الحر", "Free Fall");
    public override LabText Aim => new("قِس زمن سقوط كرة من ارتفاعات مختلفة، واحسب تسارع الجاذبية.", "Time a ball falling from different heights and calculate the acceleration of gravity.");
    public override LabText HowTo => new("غيّر الارتفاع وحده، وأسقط الكرة في كل مرة. ثم جرّب كرة أخرى من الارتفاع نفسه.", "Change only the height and drop the ball each time. Then try another ball from the same height.");
    public override IReadOnlyList<LabVariable> Variables => [new("height", new("الارتفاع", "Height"), 0.20, 1.50, 0.05, 0.60, "cm", 100)];
    public override IReadOnlyList<LabChoice> Choices => [new("ball", new("الكرة", "Ball"), [new("steel", new("فولاذ 64 g", "Steel 64 g")), new("wood", new("خشب 23.5 g", "Wood 23.5 g")), new("pingpong", new("كرة طاولة 2.7 g", "Table tennis 2.7 g"))])];
    public override IReadOnlyList<LabColumn> Columns =>
    [
        new("time", new("الزمن", "Time"), "s", 4),
        new("square", new("مربع الزمن", "Time squared"), "s²", 4, 1, true),
        new("gravity", new("التسارع المحسوب", "Calculated acceleration"), "m/s²", 2, 1, true)
    ];
    public override IReadOnlyList<LabGraph> Graphs =>
    [
        new("square", "square", "height", new("الارتفاع مع مربع الزمن", "Height against time squared"), new("ميل الخط يساوي نصف تسارع السقوط.", "The slope is half the acceleration of the fall."), "m/s²"),
        new("time", "time", "height", new("الارتفاع مع الزمن", "Height against time"), new("", ""))
    ];
    public override LabPrediction Prediction => new(new("كرة فولاذ وكرة خشب تسقطان من الارتفاع نفسه. أيهما تصل أولًا؟", "A steel ball and a wooden ball fall from the same height. Which one lands first?"),
        [new("steel", new("الفولاذ بفارق واضح", "The steel ball, clearly")), new("together", new("تصلان معًا تقريبًا", "Nearly at the same time")), new("wood", new("الخشب", "The wooden ball"))],
        "together", new("تسارع السقوط لا يعتمد على الكتلة. الهواء وحده يصنع فرقًا صغيرًا، ويظهر أكثر مع الكرة الخفيفة جدًا.", "The acceleration of a fall does not depend on the mass. Only the air makes a small difference, and it shows most with a very light ball."));
    public override IReadOnlyList<LabText> Hints =>
    [
        new("ما الذي يتغير عندما ترفع المغناطيس: الزمن، أم التسارع، أم كلاهما؟", "What changes when you raise the magnet: the time, the acceleration, or both?"),
        new("استخدم الكرة نفسها لأربعة ارتفاعات مختلفة على الأقل.", "Use the same ball for at least four different heights."),
        new("ارسم الارتفاع مع مربع الزمن بدل الزمن. ما شكل النقاط؟", "Plot the height against the time squared instead of the time. What shape do the points make?")
    ];
    public override IReadOnlyList<LabText> Questions =>
    [
        new("لو ضاعفت الارتفاع، هل يتضاعف الزمن أيضًا؟", "If you double the height, does the time double too?"),
        new("لماذا يصل زمن كرة الطاولة أطول من زمن كرة الفولاذ؟", "Why does the table tennis ball take longer than the steel ball?"),
        new("أين تكون سرعة الكرة أكبر: في منتصف السقوط أم قبل اللوح بقليل؟", "Where is the ball fastest: halfway down or just above the plate?")
    ];
    public override LabText Law => new("في السقوط الحر من السكون: h = ½ g t². التسارع g يساوي نحو 9.8 m/s² قرب سطح الأرض، وهو نفسه لكل الأجسام عندما تُهمل مقاومة الهواء. مقاومة الهواء تؤخر الأجسام الخفيفة أكثر.",
        "For a free fall from rest: h = ½ g t². The acceleration g is about 9.8 m/s² near the surface of the Earth, and it is the same for all bodies when air resistance is negligible. Air resistance delays light bodies more.");
    public override IReadOnlyList<string> Topics => ["السقوط الحر", "سقوط", "جاذبيه", "تسارع الجاذبيه", "free fall", "falling", "gravity"];

    protected override void Read(LabSettings s, Dictionary<string, double?> values)
    {
        var (mass, radius) = Balls[s.Choice("ball")];
        var time = LabPhysics.Reading(LabPhysics.FallTime(s.Number("height"), mass, radius), 0.0001);
        values["time"] = time;
        values["square"] = time * time;
        values["gravity"] = 2 * s.Number("height") / (time * time);
    }

    protected override IEnumerable<LabFinding> Explain(IReadOnlyList<LabRow> rows)
    {
        if (rows.Select(r => r.Settings.Number("height")).Distinct().Count() < 2) yield return Tip("الارتفاع لم يتغير بعد. ارفع المغناطيس أو اخفضه.", "The height has not changed yet. Raise or lower the magnet.");
        var balls = rows.GroupBy(r => r.Settings.Choice("ball")).ToDictionary(g => g.Key, g => g.Average(r => r["gravity"]!.Value));
        foreach (var (ball, name) in new[] { ("steel", new LabText("كرة الفولاذ", "the steel ball")), ("wood", new LabText("كرة الخشب", "the wooden ball")) })
            if (balls.TryGetValue(ball, out var mean)) yield return Result($"متوسط التسارع مع {name.Ar} هو {N(mean, 2)} m/s².", $"The mean acceleration with {name.En} is {N(mean, 2)} m/s².");
        if (balls.TryGetValue("pingpong", out var light))
            yield return Unexpected($"مع كرة الطاولة كان التسارع المحسوب {N(light, 2)} m/s² فقط: الهواء يؤخر الكرة الخفيفة، فلا تنطبق h = ½ g t² عليها تمامًا.", $"With the table tennis ball the calculated acceleration is only {N(light, 2)} m/s²: the air slows a light ball, so h = ½ g t² does not fit it exactly.");
    }
}
