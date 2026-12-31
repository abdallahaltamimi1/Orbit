namespace Orbit.Web.Lab.Experiments;

/// <summary>A laser meets a mirror or a half-round block in the middle of a disc with angles. All angles are counted from the normal.</summary>
public sealed class LightRays : LabExperiment
{
    private static readonly Dictionary<string, double> Index = new() { ["glass"] = 1.517, ["water"] = 1.333, ["acrylic"] = 1.491, ["flint"] = 1.62 };

    public override string Id => "light";
    public override LabText Title => new("انعكاس الضوء وانكساره", "Reflection and Refraction");
    public override LabText Aim => new("قِس زوايا الانعكاس والانكسار، واحسب معامل انكسار المادة.", "Measure the angles of reflection and refraction, and calculate the refractive index of a material.");
    public override LabText HowTo => new("ابدأ بالمرآة، ثم ضع القطعة الشفافة. أدر الليزر وحده وسجّل الزوايا في كل مرة.", "Start with the mirror, then use the clear block. Turn only the laser and record the angles each time.");
    public override IReadOnlyList<LabVariable> Variables => [new("angle", new("زاوية السقوط", "Angle of incidence"), 0, 80, 1, 30, "°")];
    public override IReadOnlyList<LabChoice> Choices =>
    [
        new("setup", new("السطح", "Surface"), [new("mirror", new("مرآة", "Mirror")), new("into", new("من الهواء إلى المادة", "Air into the block")), new("out", new("من المادة إلى الهواء", "Block into the air"))]),
        new("material", new("مادة القطعة", "Block"), [new("glass", new("زجاج", "Glass")), new("water", new("ماء", "Water")), new("acrylic", new("أكريليك", "Acrylic")), new("flint", new("زجاج صواني", "Flint glass"))])
    ];
    public override IReadOnlyList<LabColumn> Columns =>
    [
        new("reflected", new("زاوية الانعكاس", "Angle of reflection"), "°", 1),
        new("refracted", new("زاوية الانكسار", "Angle of refraction"), "°", 1),
        new("sineIn", new("جيب زاوية السقوط", "Sine of incidence"), "", 3, 1, true),
        new("sineOut", new("جيب زاوية الانكسار", "Sine of refraction"), "", 3, 1, true),
        new("index", new("معامل الانكسار", "Refractive index"), "", 2, 1, true)
    ];
    public override IReadOnlyList<LabGraph> Graphs =>
    [
        new("snell", "sineOut", "sineIn", new("جيب السقوط مع جيب الانكسار", "sin i against sin r"), new("ميل الخط يساوي معامل انكسار المادة عندما يدخل الضوء من الهواء.", "When the light comes from the air, the slope is the refractive index of the block.")),
        new("mirror", "angle", "reflected", new("زاوية الانعكاس مع زاوية السقوط", "Angle of reflection against incidence"), new("ميل الخط 1: الزاويتان متساويتان.", "The slope is 1: the two angles are equal."))
    ];
    public override LabPrediction Prediction => new(new("شعاع ينتقل من الهواء إلى الزجاج بزاوية. إلى أين ينحرف؟", "A ray goes from air into glass at an angle. Which way does it bend?"),
        [new("towards", new("نحو العمود المقام", "Towards the normal")), new("straight", new("يستمر مستقيمًا", "It goes straight on")), new("away", new("بعيدًا عن العمود المقام", "Away from the normal"))],
        "towards", new("الضوء أبطأ في الزجاج، فينحرف نحو العمود المقام وتكون زاوية الانكسار أصغر.", "Light is slower in glass, so it bends towards the normal and the angle of refraction is smaller."));
    public override IReadOnlyList<LabText> Hints =>
    [
        new("تُقاس الزوايا من الخط المتقطع، وهو العمود المقام، لا من السطح.", "The angles are counted from the dashed line, the normal, not from the surface."),
        new("ثبّت المادة وأدر الليزر إلى أربع زوايا مختلفة. قارن جيب الزاويتين.", "Keep the block and turn the laser to four different angles. Compare the sines of the two angles."),
        new("اجعل الضوء يخرج من المادة إلى الهواء وزد الزاوية ببطء. هل يخرج الشعاع دائمًا؟", "Let the light leave the block into the air and slowly increase the angle. Does a ray always come out?")
    ];
    public override IReadOnlyList<LabText> Questions =>
    [
        new("ماذا يحدث للشعاع عندما تكون زاوية السقوط صفرًا؟", "What happens to the ray when the angle of incidence is zero?"),
        new("لماذا لا ينحرف الشعاع عند السطح المستدير للقطعة؟", "Why does the ray not bend at the round side of the block?"),
        new("أي مادة تحرف الضوء أكثر عند الزاوية نفسها: الماء أم الزجاج؟", "Which bends light more at the same angle: water or glass?")
    ];
    public override LabText Law => new("في الانعكاس: زاوية السقوط تساوي زاوية الانعكاس. في الانكسار ينطبق قانون سنل: n₁ sin θ₁ = n₂ sin θ₂. عندما يخرج الضوء من مادة إلى الهواء بزاوية أكبر من الزاوية الحرجة ينعكس كله، وهذا هو الانعكاس الكلي الداخلي.",
        "In reflection the angle of incidence equals the angle of reflection. Refraction follows Snell's law: n₁ sin θ₁ = n₂ sin θ₂. When light leaves a block into the air at more than the critical angle, all of it is reflected: total internal reflection.");
    public override IReadOnlyList<string> Topics => ["انكسار الضوء", "انعكاس الضوء", "انكسار", "انعكاس", "الضوء", "مرايا", "عدسات", "سنل", "بصريات", "refraction", "reflection", "light", "mirror", "optics", "snell"];

    protected override void Read(LabSettings s, Dictionary<string, double?> values)
    {
        var (angle, setup, index) = (s.Number("angle"), s.Choice("setup"), Index[s.Choice("material")]);
        values["sineIn"] = LabPhysics.Sin(angle);
        if (setup == "mirror") { values["reflected"] = angle; return; }
        var rays = setup == "into" ? LabPhysics.Refract(angle, 1, index) : LabPhysics.Refract(angle, index, 1);
        values["reflected"] = angle;
        if (rays.Refracted is not { } bent) return;
        var read = LabPhysics.Reading(bent, 0.5);   // the disc has a line for each degree; half a degree can be judged
        values["refracted"] = read;
        values["sineOut"] = LabPhysics.Sin(read);
        // The index of the block: the larger sine is the one in the air.
        if (angle > 0 && read > 0) values["index"] = setup == "into" ? LabPhysics.Sin(angle) / LabPhysics.Sin(read) : LabPhysics.Sin(read) / LabPhysics.Sin(angle);
    }

    protected override IEnumerable<LabFinding> Explain(IReadOnlyList<LabRow> rows)
    {
        if (rows.Select(r => r.Settings.Number("angle")).Distinct().Count() < 2) yield return Tip("الزاوية لم تتغير بعد. أدر الليزر.", "The angle has not changed yet. Turn the laser.");
        if (rows.Any(r => r.Settings.Choice("setup") == "mirror" && r.Settings.Number("angle") > 0)) yield return Result("على المرآة كانت زاوية الانعكاس مساوية لزاوية السقوط في كل قراءة.", "On the mirror the angle of reflection was equal to the angle of incidence in every reading.");
        foreach (var group in rows.Where(r => r["index"] is not null).GroupBy(r => r.Settings.Choice("material")))
        {
            var name = Choices[1].Options.First(o => o.Key == group.Key).Name;
            yield return Result($"معامل انكسار المادة ({name.Ar}) من قراءاتك: {N(group.Average(r => r["index"]!.Value), 2)}.", $"The refractive index of the block ({name.En.ToLowerInvariant()}) from your readings: {N(group.Average(r => r["index"]!.Value), 2)}.");
        }
        if (rows.FirstOrDefault(r => r.Settings.Choice("setup") == "out" && r["refracted"] is null) is { } total)
            yield return Unexpected($"في القراءة {total.Number} لم يخرج شعاع من القطعة عند {N(total.Settings.Number("angle"), 0)}°: تجاوزت الزاوية الحرجة، فانعكس الضوء كله داخل القطعة.", $"In reading {total.Number} no ray left the block at {N(total.Settings.Number("angle"), 0)}°: the critical angle was passed, so all light was reflected inside the block.");
    }

    // Sine against sine is a straight line with slope n only for light that enters one block from the air.
    protected override IEnumerable<LabRow> Comparable(LabGraph graph, IReadOnlyList<LabRow> rows) => rows.Count == 0 ? [] : graph.Key == "mirror" ? rows :
        rows.Where(r => r.Settings.Choice("setup") == "into" && rows[^1].Settings.Choice("setup") == "into" && r.Settings.Choice("material") == rows[^1].Settings.Choice("material"));
}
