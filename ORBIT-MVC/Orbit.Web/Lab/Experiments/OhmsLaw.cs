namespace Orbit.Web.Lab.Experiments;

/// <summary>A power supply, a component and two meters. The circuit is calculated with real meters, so a wrong connection shows what it shows in a laboratory.</summary>
public sealed class OhmsLaw : LabExperiment
{
    private static readonly Dictionary<string, double?> Components = new() { ["r47"] = 47, ["r100"] = 100, ["r220"] = 220, ["lamp"] = null };

    public override string Id => "ohm";
    public override LabText Title => new("قانون أوم", "Ohm's Law");
    public override LabText Aim => new("اكتشف العلاقة بين فرق الجهد والتيار في مقاومة، وقارنها بمصباح.", "Find the relation between voltage and current for a resistor, and compare it with a lamp.");
    public override LabText HowTo => new("غيّر جهد المصدر وحده وسجّل قراءتي الجهازين. ثم ضع مصباحًا مكان المقاومة.", "Change only the supply voltage and record both meters. Then put a lamp in place of the resistor.");
    public override IReadOnlyList<LabVariable> Variables => [new("voltage", new("جهد المصدر", "Supply voltage"), 0, 12, 0.5, 3, "V", 1, 1)];
    public override IReadOnlyList<LabChoice> Choices =>
    [
        new("component", new("القطعة", "Component"), [new("r100", new("مقاومة 100 Ω", "Resistor 100 Ω")), new("r47", new("مقاومة 47 Ω", "Resistor 47 Ω")), new("r220", new("مقاومة 220 Ω", "Resistor 220 Ω")), new("lamp", new("مصباح", "Lamp"))]),
        new("meters", new("توصيل الجهازين", "Meters"), [new("right", new("الأميتر على التوالي", "Ammeter in series")), new("swapped", new("الأميتر على التوازي", "Ammeter in parallel"))]),
        new("circuit", new("المفتاح", "Switch"), [new("closed", new("مغلق", "Closed")), new("open", new("مفتوح", "Open"))])
    ];
    public override IReadOnlyList<LabColumn> Columns =>
    [
        new("volts", new("فرق الجهد", "Voltage"), "V", 2),
        new("amps", new("التيار", "Current"), "mA", 1, 1000),
        new("resistance", new("الجهد ÷ التيار", "Voltage ÷ current"), "Ω", 1, 1, true)
    ];
    public override IReadOnlyList<LabGraph> Graphs => [new("ohm", "amps", "volts", new("فرق الجهد مع التيار", "Voltage against current"), new("ميل الخط يساوي المقاومة.", "The slope is the resistance."), "Ω")];
    public override LabPrediction Prediction => new(new("إذا ضاعفت فرق الجهد على مقاومة ثابتة، ماذا يحدث للتيار؟", "If you double the voltage across a fixed resistor, what happens to the current?"),
        [new("half", new("يقل إلى النصف", "It halves")), new("same", new("يبقى كما هو", "It stays the same")), new("double", new("يتضاعف", "It doubles"))],
        "double", new("في المقاومة الثابتة يتناسب التيار طرديًا مع فرق الجهد.", "In a fixed resistor the current is proportional to the voltage."));
    public override IReadOnlyList<LabText> Hints =>
    [
        new("ماذا يقيس كل جهاز؟ أحدهما في الدارة نفسها والآخر على طرفي القطعة.", "What does each meter measure? One is part of the loop, the other sits across the component."),
        new("ثبّت القطعة وغيّر الجهد أربع مرات. ماذا يحدث لناتج قسمة الجهد على التيار؟", "Keep the component and change the voltage four times. What happens to voltage divided by current?"),
        new("أعد القراءات نفسها مع المصباح وقارن عمود القسمة. ما الذي يسخن داخله؟", "Repeat the same readings with the lamp and compare the last column. What gets hot inside it?")
    ];
    public override IReadOnlyList<LabText> Questions =>
    [
        new("لماذا يوصل الأميتر على التوالي؟", "Why is the ammeter connected in series?"),
        new("أي مقاومة تعطي تيارًا أكبر عند الجهد نفسه: 47 Ω أم 220 Ω؟", "Which resistor gives more current at the same voltage: 47 Ω or 220 Ω?"),
        new("هل تبقى مقاومة المصباح ثابتة عندما يشتد ضوؤه؟", "Does the resistance of the lamp stay the same when it glows brighter?")
    ];
    public override LabText Law => new("قانون أوم: V = I R. في المقاومة الثابتة يبقى V ÷ I ثابتًا. فتيل المصباح يسخن مع زيادة التيار فتزداد مقاومته، ولذلك لا يعطي خطًا مستقيمًا. الأميتر يوصل على التوالي والفولتميتر على التوازي.",
        "Ohm's law: V = I R. For a fixed resistor V ÷ I stays constant. The filament of a lamp gets hotter with more current and its resistance rises, so it does not give a straight line. The ammeter goes in series and the voltmeter in parallel.");
    public override IReadOnlyList<string> Topics => ["قانون اوم", "اوم", "مقاومه", "التيار الكهربائي", "داره", "فرق الجهد", "كهرباء", "ohm", "resistance", "circuit", "voltage", "electric current"];

    protected override void Read(LabSettings s, Dictionary<string, double?> values)
    {
        var circuit = LabPhysics.Current(s.Number("voltage"), Components[s.Choice("component")], s.Choice("meters") == "swapped", s.Choice("circuit") == "closed");
        var (volts, amps) = (LabPhysics.Reading(circuit.Volts, 0.01), LabPhysics.Reading(circuit.Amps, 0.0001));
        values["volts"] = volts;
        values["amps"] = amps;
        values["resistance"] = amps > 0 ? volts / amps : null;
    }

    protected override IEnumerable<LabFinding> Explain(IReadOnlyList<LabRow> rows)
    {
        if (rows.FirstOrDefault(r => r.Settings.Choice("circuit") == "open") is { } open)
            yield return Mistake($"في القراءة {open.Number} كان المفتاح مفتوحًا، فلم يمر تيار. أغلقه قبل القراءة.", $"In reading {open.Number} the switch was open, so no current flowed. Close it before you read.");
        if (rows.FirstOrDefault(r => r.Settings.Choice("meters") == "swapped" && r.Settings.Choice("circuit") == "closed") is { } swapped)
            yield return Mistake($"في القراءة {swapped.Number} تبادل الجهازان مكانيهما: الأميتر على طرفي القطعة والفولتميتر داخل الدارة، ومقاومته الكبيرة أوقفت التيار تقريبًا. أعد الأميتر إلى التوالي.",
                $"In reading {swapped.Number} the meters had changed places: the ammeter was across the component and the voltmeter stood in the loop, where its huge resistance stopped nearly all current. Put the ammeter back in series.");
        var good = rows.Where(r => r["resistance"] is not null && r.Settings.Choice("meters") == "right").ToList();
        foreach (var group in good.Where(r => r.Settings.Choice("component") != "lamp").GroupBy(r => r.Settings.Choice("component")))
            if (group.Count() >= 2)
                yield return Result($"مع {Name(group.Key).Ar} بقي ناتج الجهد ÷ التيار قريبًا من {N(group.Average(r => r["resistance"]!.Value), 1)} Ω.", $"With the {Name(group.Key).En.ToLowerInvariant().Replace("ω", "Ω")}, voltage ÷ current stayed close to {N(group.Average(r => r["resistance"]!.Value), 1)} Ω.");
        var lamp = good.Where(r => r.Settings.Choice("component") == "lamp").OrderBy(r => r["volts"]).ToList();
        if (lamp.Count >= 2 && lamp[^1]["volts"] > lamp[0]["volts"])
            yield return Unexpected($"مقاومة المصباح لم تبقَ ثابتة: من {N(lamp[0]["resistance"]!.Value, 1)} Ω عند {N(lamp[0]["volts"]!.Value, 2)} V إلى {N(lamp[^1]["resistance"]!.Value, 1)} Ω عند {N(lamp[^1]["volts"]!.Value, 2)} V. الفتيل يسخن فتزداد مقاومته.",
                $"The resistance of the lamp did not stay constant: from {N(lamp[0]["resistance"]!.Value, 1)} Ω at {N(lamp[0]["volts"]!.Value, 2)} V to {N(lamp[^1]["resistance"]!.Value, 1)} Ω at {N(lamp[^1]["volts"]!.Value, 2)} V. The filament gets hotter and its resistance rises.");
    }

    private LabText Name(string component) => Choices[0].Options.First(o => o.Key == component).Name;

    // A lamp gives no straight line, and a wrong circuit gives no resistance.
    protected override IEnumerable<LabRow> Comparable(LabGraph graph, IReadOnlyList<LabRow> rows) => rows.Count == 0 || rows[^1].Settings.Choice("component") == "lamp" ? [] :
        rows.Where(r => r["resistance"] is not null && r.Settings.Choice("meters") == "right" && r.Settings.Choice("component") == rows[^1].Settings.Choice("component"));
}
