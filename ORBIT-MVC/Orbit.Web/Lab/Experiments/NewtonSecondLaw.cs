namespace Orbit.Web.Lab.Experiments;

/// <summary>A cart on a track, pulled over a pulley by a hanging mass. The timer runs from the release to the light gate.</summary>
public sealed class NewtonSecondLaw : LabExperiment
{
    private static readonly Dictionary<string, double> Friction = new() { ["none"] = 0, ["light"] = 0.02, ["strong"] = 0.06 };

    public override string Id => "newton";
    public override LabText Title => new("قانون نيوتن الثاني", "Newton's Second Law");
    public override LabText Aim => new("اكتشف كيف يعتمد تسارع عربة على القوة التي تسحبها وعلى الكتلة.", "Find out how the acceleration of a cart depends on the pulling force and on the mass.");
    public override LabText HowTo => new("غيّر الكتلة المعلقة وحدها، وشغّل العربة في كل مرة، ثم انظر إلى التسارع.", "Change only the hanging mass, run the cart each time, and watch the acceleration.");
    public override IReadOnlyList<LabVariable> Variables =>
    [
        new("hanging", new("الكتلة المعلقة", "Hanging mass"), 0.01, 0.10, 0.01, 0.03, "g", 1000),
        new("cart", new("كتلة العربة", "Cart mass"), 0.25, 1.25, 0.25, 0.50, "kg", 1, 2),
        new("distance", new("المسافة إلى البوابة", "Distance to the gate"), 0.20, 0.80, 0.05, 0.60, "cm", 100)
    ];
    public override IReadOnlyList<LabChoice> Choices => [new("friction", new("الاحتكاك", "Friction"), [new("none", new("مهمل", "Negligible")), new("light", new("قليل", "Light")), new("strong", new("كبير", "Strong"))])];
    public override IReadOnlyList<LabColumn> Columns =>
    [
        new("time", new("الزمن", "Time"), "s", 3),
        new("force", new("القوة الساحبة", "Pulling force"), "N", 3, 1, true),
        new("mass", new("الكتلة الكلية", "Total mass"), "kg", 2, 1, true),
        new("acceleration", new("التسارع", "Acceleration"), "m/s²", 3, 1, true)
    ];
    public override IReadOnlyList<LabGraph> Graphs =>
    [
        new("force", "force", "acceleration", new("التسارع مع القوة", "Acceleration against force"), new("ميل الخط يساوي تقريبًا مقلوب الكتلة الكلية.", "The slope is about one divided by the total mass."), "1/kg"),
        new("mass", "mass", "acceleration", new("التسارع مع الكتلة", "Acceleration against mass"), new("", ""))
    ];
    public override LabPrediction Prediction => new(new("إذا ضاعفت القوة التي تسحب العربة وبقيت الكتلة نفسها، ماذا يحدث للتسارع؟", "If you double the pulling force and keep the mass, what happens to the acceleration?"),
        [new("same", new("يبقى كما هو", "It stays the same")), new("double", new("يتضاعف", "It doubles")), new("four", new("يصبح أربعة أمثال", "It becomes four times as large"))],
        "double", new("التسارع يتناسب طرديًا مع القوة المحصلة عندما تثبت الكتلة.", "With a constant mass, the acceleration is proportional to the net force."));
    public override IReadOnlyList<LabText> Hints =>
    [
        new("أي قوة تسحب العربة؟ انظر إلى ما يتدلى من البكرة.", "Which force pulls the cart? Look at what hangs from the pulley."),
        new("ثبّت كتلة العربة والمسافة والاحتكاك، وغيّر الكتلة المعلقة وحدها.", "Keep the cart, the distance and the friction, and change only the hanging mass."),
        new("قارن قراءتين تضاعفت القوة بينهما: كم مرة تغيّر التسارع؟", "Compare two readings where the force doubled: how many times did the acceleration change?")
    ];
    public override IReadOnlyList<LabText> Questions =>
    [
        new("لماذا تتحرك العربة والكتلة المعلقة بالتسارع نفسه؟", "Why do the cart and the hanging mass have the same acceleration?"),
        new("ماذا تتوقع للزمن إذا زدت كتلة العربة وبقيت القوة نفسها؟", "What do you expect for the time if you make the cart heavier and keep the force?"),
        new("لماذا نحسب كتلة العربة والكتلة المعلقة معًا؟", "Why do we count the cart and the hanging mass together?")
    ];
    public override LabText Law => new("القوة المحصلة تساوي الكتلة ضرب التسارع: F = m a. القوة الساحبة هنا هي وزن الكتلة المعلقة، وهي تسرّع العربة والكتلة المعلقة معًا. الاحتكاك يعاكس الحركة فيقلل القوة المحصلة.",
        "The net force equals mass times acceleration: F = m a. The pulling force here is the weight of the hanging mass, and it accelerates the cart and the hanging mass together. Friction acts against the motion and makes the net force smaller.");
    public override IReadOnlyList<string> Topics => ["نيوتن الثاني", "القانون الثاني", "نيوتن", "القوة والتسارع", "القوه والحركه", "قوى", "تسارع", "احتكاك", "newton", "second law", "force", "acceleration", "friction"];

    protected override void Read(LabSettings s, Dictionary<string, double?> values)
    {
        var (cart, hanging, distance) = (s.Number("cart"), s.Number("hanging"), s.Number("distance"));
        var run = LabPhysics.Cart(cart, hanging, Friction[s.Choice("friction")], distance);
        var time = run.Time is { } t ? LabPhysics.Reading(t, 0.001) : (double?)null;
        values["time"] = time;
        values["force"] = hanging * LabPhysics.G;
        values["mass"] = cart + hanging;
        values["acceleration"] = time is { } read ? 2 * distance / (read * read) : 0;
    }

    protected override IEnumerable<LabFinding> Explain(IReadOnlyList<LabRow> rows)
    {
        if (rows.FirstOrDefault(r => r["time"] is null) is { } still)
            yield return Unexpected($"في القراءة {still.Number} لم تتحرك العربة: وزن الكتلة المعلقة ({N(still["force"]!.Value, 3)} N) أصغر من الاحتكاك الذي يستطيع إيقافها.",
                $"In reading {still.Number} the cart did not move: the weight of the hanging mass ({N(still["force"]!.Value, 3)} N) is smaller than the friction that can hold the cart.");
        if (rows.Select(r => r["force"]).Distinct().Count() < 2)
            yield return Tip("القوة لم تتغير بعد. غيّر الكتلة المعلقة لترى أثرها.", "The force has not changed yet. Change the hanging mass to see its effect.");
        if (rows.LastOrDefault(r => r["time"] is not null) is not { } last) yield break;
        var (force, product) = (last["force"]!.Value, last["mass"]!.Value * last["acceleration"]!.Value);
        if (last.Settings.Choice("friction") == "none")
            yield return Result($"في القراءة {last.Number}: الكتلة ضرب التسارع تساوي {N(product, 3)} N، والقوة الساحبة {N(force, 3)} N.", $"In reading {last.Number}: mass times acceleration is {N(product, 3)} N, and the pulling force is {N(force, 3)} N.");
        else
            yield return Unexpected($"في القراءة {last.Number}: الكتلة ضرب التسارع {N(product, 3)} N، أي أقل من القوة الساحبة {N(force, 3)} N. الفرق {N(force - product, 3)} N هو قوة الاحتكاك.",
                $"In reading {last.Number}: mass times acceleration is {N(product, 3)} N, less than the pulling force of {N(force, 3)} N. The difference of {N(force - product, 3)} N is the friction.");
    }

    // The mass graph needs the same force; both graphs need the same friction, and the force graph the same cart.
    protected override IEnumerable<LabRow> Comparable(LabGraph graph, IReadOnlyList<LabRow> rows) =>
        graph.Key == "mass" ? [] : base.Comparable(graph, rows).Where(r => r["time"] is not null && Math.Abs(r.Settings.Number("cart") - rows[^1].Settings.Number("cart")) < 1e-9);
}
