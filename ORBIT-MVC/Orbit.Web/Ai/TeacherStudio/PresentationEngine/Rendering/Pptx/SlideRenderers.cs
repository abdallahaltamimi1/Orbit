using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Icons;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;
using static Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx.ShapeHelpers;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

/// <summary>One native-shape renderer per SlideLayout. Every one is parameterized by the slide's own data -
/// none of them knows about "Units of Measurement" or any other specific lesson (see the architecture doc's
/// "do not hardcode" requirement, verified by SampleData/ covering four unrelated subjects).</summary>
public static class SlideRenderers
{
    private const long MarginX = 457200; // 0.5in
    private const double SlideWIn = 13.333, SlideHIn = 7.5;

    public static P.Slide Render(SlidePart part, SlideSpec slide, bool rtl)
    {
        var dark = slide.Layout is SlideLayout.Title or SlideLayout.Summary;
        var tree = EmptyTree();
        var slideEl = new P.Slide(new P.CommonSlideData(tree), new P.ColorMapOverride(new D.MasterColorMapping()));
        SetBackground(slideEl, dark ? OrbitDeckTheme.Navy : OrbitDeckTheme.BgLight);

        switch (slide.Layout)
        {
            case SlideLayout.Title: RenderTitle(tree, part, slide.Title!, rtl); break;
            case SlideLayout.ObjectivesGrid: RenderObjectivesGrid(tree, part, slide.ObjectivesGrid!, rtl); break;
            case SlideLayout.ConceptTable: RenderConceptTable(tree, slide.ConceptTable!, rtl); break;
            case SlideLayout.Flowchart: RenderFlowchart(tree, slide.Flowchart!, rtl); break;
            case SlideLayout.WorkedExample: RenderWorkedExample(tree, slide.WorkedExample!, rtl); break;
            case SlideLayout.RealLifeScene: RenderRealLifeScene(tree, part, slide.RealLifeScene!, rtl); break;
            case SlideLayout.Activity: RenderActivity(tree, slide.Activity!, rtl); break;
            case SlideLayout.Assessment: RenderAssessment(tree, slide.Assessment!, rtl); break;
            case SlideLayout.Summary: RenderSummary(tree, slide.Summary!, rtl); break;
            case SlideLayout.Section: RenderSection(tree, slide.Section!, rtl); break;
            case SlideLayout.Question: RenderQuestion(tree, slide.Question!, rtl); break;
            case SlideLayout.Diagram: RenderDiagram(tree, slide.Diagram!, rtl); break;
            case SlideLayout.Chart: RenderChart(tree, part, slide.Chart!, rtl); break;
        }
        return slideEl;
    }

    private static void SetBackground(P.Slide slide, string hex) =>
        slide.CommonSlideData!.InsertAt(new P.Background(new P.BackgroundProperties(
            new D.SolidFill(new D.RgbColorModelHex { Val = hex }))), 0);

    private static P.ShapeTree EmptyTree() => new(
        new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
            new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
        new P.GroupShapeProperties(new D.TransformGroup()));

    private static void Heading(P.ShapeTree tree, string heading, bool rtl, bool onDark, string? englishSub = null)
    {
        var color = onDark ? OrbitDeckTheme.White : OrbitDeckTheme.Navy;
        var paras = new List<Para> { Tx(heading, bold: true) };
        tree.Append(TextBox("Heading", MarginX, In(0.35), In(SlideWIn) - 2 * MarginX, In(0.9), paras, 28, color, rtl, rtl ? "r" : "l"));
        // Aqua reads on the dark slides only; on a light slide the subheading uses the dark teal.
        var subColor = onDark ? OrbitDeckTheme.Accent : OrbitDeckTheme.PrimaryDark;
        if (englishSub is not null)
            tree.Append(TextBox("HeadingEn", MarginX, In(0.95), In(SlideWIn) - 2 * MarginX, In(0.4),
                new List<Para> { Tx(englishSub, colorHex: subColor) }, 13, subColor, false, "l"));
    }

    private static void RenderTitle(P.ShapeTree tree, SlidePart part, TitleContent c, bool rtl)
    {
        tree.Append(Filled("Circle", D.ShapeTypeValues.Ellipse, In(8.6), In(0.8), In(4.2), In(4.2), OrbitDeckTheme.PrimaryDark));
        tree.Append(Icon(part, c.IconName, IconTint.White, In(10.2), In(2.4), In(1.4)));
        // A long topic wraps: the size steps down and the box is tall enough for two lines, so the subtitle below is never covered.
        var topicSize = c.Heading.Length <= 22 ? 40 : c.Heading.Length <= 40 ? 32 : 26;
        tree.Append(TextBox("Topic", In(0.8), In(1.9), In(7.4), In(1.8),
            new List<Para> { Tx(c.Heading, bold: true) }, topicSize, OrbitDeckTheme.White, rtl, rtl ? "r" : "l"));
        var subRtl = rtl && c.EnglishSubheading.Any(ch => ch is >= '\u0600' and <= '\u06FF');
        tree.Append(TextBox("TopicEn", In(0.8), In(3.85), In(7.4), In(0.5),
            new List<Para> { Tx(c.EnglishSubheading) }, 16, OrbitDeckTheme.Accent, subRtl, subRtl ? "r" : "l"));
        tree.Append(TextBox("Hook", In(0.8), In(4.5), In(7.4), In(1.3),
            c.HookQuestion.Split('\n').Select(x => Tx(x)).ToList(), 15, OrbitDeckTheme.TextOnNavy, rtl, rtl ? "r" : "l"));
    }

    private static void RenderObjectivesGrid(P.ShapeTree tree, SlidePart part, ObjectivesGridContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        var cols = Math.Min(3, c.Objectives.Count);
        var cellW = (In(SlideWIn) - 2 * MarginX) / Math.Max(1, cols);
        for (var i = 0; i < c.Objectives.Count; i++)
        {
            var row = i / cols; var col = i % cols;
            var x = MarginX + col * cellW; var y = In(1.7) + row * In(2.0);
            tree.Append(Filled($"ObjBg{i}", D.ShapeTypeValues.RoundRectangle, x + In(0.15), y, cellW - In(0.3), In(1.8), OrbitDeckTheme.White));
            tree.Append(Filled($"ObjCircle{i}", D.ShapeTypeValues.Ellipse, x + In(0.35), y + In(0.2), In(0.6), In(0.6), OrbitDeckTheme.Accent));
            tree.Append(Icon(part, c.Objectives[i].IconName, IconTint.Navy, x + In(0.48), y + In(0.33), In(0.34)));
            tree.Append(TextBox($"ObjText{i}", x + In(0.15), y + In(0.95), cellW - In(0.3), In(0.8),
                new List<Para> { Tx(c.Objectives[i].Text) }, 12, OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
        }
    }

    private static void RenderConceptTable(P.ShapeTree tree, ConceptTableContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        tree.Append(TextBox("Intro", MarginX, In(1.4), In(SlideWIn) - 2 * MarginX, In(0.5),
            new List<Para> { Tx(c.Intro) }, 13, OrbitDeckTheme.Slate, rtl, rtl ? "r" : "l"));
        var tableH = c.CalloutFormula is null ? In(4.6) : In(3.6);
        tree.Append(Table(c.Rows, MarginX, In(2.0), In(SlideWIn) - 2 * MarginX, tableH, rtl, rtl && c.FollowsDirection));
        if (c.CalloutFormula is not null)
        {
            var y = In(5.75);
            tree.Append(Filled("Callout", D.ShapeTypeValues.RoundRectangle, MarginX, y, In(SlideWIn) - 2 * MarginX, In(0.95), OrbitDeckTheme.Surface2));
            tree.Append(TextBox("CalloutLabel", MarginX + In(0.2), y + In(0.1), In(6), In(0.4),
                new List<Para> { Tx(c.CalloutLabel ?? "") }, 12, OrbitDeckTheme.Slate, rtl, rtl ? "r" : "l"));
            tree.Append(TextBox("CalloutFormula", MarginX + In(0.2), y + In(0.45), In(8), In(0.45),
                new List<Para> { new([new Run(c.CalloutFormula)]) }, 15, OrbitDeckTheme.PrimaryDark, false, "l"));
        }
    }

    private static void RenderFlowchart(P.ShapeTree tree, FlowchartContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        var n = c.Nodes.Count;
        var boxW = In(1.5); var gap = (In(SlideWIn) - 2 * MarginX - n * boxW) / Math.Max(1, n - 1);
        var y = In(1.9);
        for (var i = 0; i < n; i++)
        {
            var x = MarginX + i * (boxW + gap);
            tree.Append(Filled($"Node{i}", D.ShapeTypeValues.RoundRectangle, x, y, boxW, In(0.7), OrbitDeckTheme.Primary,
                textColorHex: OrbitDeckTheme.White, text: c.Nodes[i].Label, textSizePt: 16));
            if (i < n - 1)
            {
                var ax = x + boxW; var aw = gap;
                tree.Append(Filled($"Arrow{i}", D.ShapeTypeValues.RightArrow, ax + In(0.1), y + In(0.15), aw - In(0.2), In(0.4), OrbitDeckTheme.PrimaryDark));
                if (i < c.EdgeLabels.Count)
                    tree.Append(TextBox($"EdgeLabel{i}", ax, y + In(0.75), aw, In(0.35),
                        new List<Para> { Tx(c.EdgeLabels[i]) }, 10, OrbitDeckTheme.Slate, false, "ctr"));
            }
        }
        if (c.Examples is { Count: > 0 })
        {
            var exY = In(3.1); var exCount = c.Examples.Count;
            var exW = (In(SlideWIn) - 2 * MarginX - (exCount - 1) * In(0.3)) / exCount;
            for (var i = 0; i < exCount; i++)
            {
                var x = MarginX + i * (exW + In(0.3));
                tree.Append(Filled($"Ex{i}", D.ShapeTypeValues.RoundRectangle, x, exY, exW, In(3.3), OrbitDeckTheme.White));
                tree.Append(TextBox($"ExText{i}", x + In(0.15), exY + In(0.15), exW - In(0.3), In(3.0),
                    new List<Para> { Tx(c.Examples[i].Text) }, 11, OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
            }
        }
    }

    private static void RenderWorkedExample(P.ShapeTree tree, WorkedExampleContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        // Reading order: the given statement comes first, so it sits on the right in a right-to-left slide.
        long givenX = rtl ? In(6.9) : MarginX, findX = rtl ? MarginX : In(6.9);
        tree.Append(Filled("GivenBox", D.ShapeTypeValues.RoundRectangle, givenX, In(1.6), In(5.7), In(1.0), OrbitDeckTheme.White));
        tree.Append(TextBox("Given", givenX + In(0.2), In(1.75), In(5.3), In(0.7),
            new List<Para> { Tx(c.Given) }, 13, OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
        tree.Append(Filled("FindBox", D.ShapeTypeValues.RoundRectangle, findX, In(1.6), In(5.7), In(1.0), OrbitDeckTheme.White));
        tree.Append(TextBox("Find", findX + In(0.2), In(1.75), In(5.3), In(0.7),
            new List<Para> { Tx(c.Find) }, 13, OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
        var y0 = In(2.9);
        for (var i = 0; i < c.Steps.Count; i++)
        {
            var step = c.Steps[i];
            var runs = step.IsFormula
                ? SplitFormulaRuns(step.Text)
                : new List<Run> { new(step.Text) };
            tree.Append(TextBox($"Step{i}", MarginX, y0 + i * In(0.55), In(SlideWIn) - 2 * MarginX, In(0.5),
                new List<Para> { new(runs) }, step.IsFormula ? 16 : 13, step.IsFormula ? OrbitDeckTheme.PrimaryDark : OrbitDeckTheme.Navy,
                step.IsFormula ? false : rtl, step.IsFormula ? "l" : (rtl ? "r" : "l")));
        }
        tree.Append(Filled("Answer", D.ShapeTypeValues.RoundRectangle, MarginX, In(6.0), In(SlideWIn) - 2 * MarginX, In(0.85), OrbitDeckTheme.PrimaryDark,
            textColorHex: OrbitDeckTheme.White, text: c.Answer, textSizePt: 16, rtl: rtl && c.Answer.Any(ch => ch is >= '\u0600' and <= '\u06FF'))); // a formula answer stays LTR; an Arabic sentence follows the slide direction
    }

    private static void RenderRealLifeScene(P.ShapeTree tree, SlidePart part, RealLifeSceneContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        var icons = c.Icons;
        switch (c.Template)
        {
            case SceneTemplate.RadialWheel:
                var cx = In(SlideWIn / 2); var cy = In(4.1); var radius = In(2.1);
                tree.Append(Filled("WheelBg", D.ShapeTypeValues.Ellipse, cx - radius, cy - radius, radius * 2, radius * 2, OrbitDeckTheme.PrimaryDark));
                tree.Append(Filled("WheelCenter", D.ShapeTypeValues.Ellipse, cx - In(0.7), cy - In(0.7), In(1.4), In(1.4), OrbitDeckTheme.White));
                if (icons.Count > 0)
                    tree.Append(TextBox("WheelCenterText", cx - In(0.6), cy - In(0.3), In(1.2), In(0.6),
                        new List<Para> { new([new Run(icons[0].Label ?? "", true)]) }, 24, OrbitDeckTheme.Navy, false, "ctr"));
                for (var i = 1; i < icons.Count; i++)
                {
                    var angle = 2 * Math.PI * (i - 1) / Math.Max(1, icons.Count - 1) - Math.PI / 2;
                    var ix = cx + (long)(radius * 0.68 * Math.Cos(angle)) - In(0.45);
                    var iy = cy + (long)(radius * 0.68 * Math.Sin(angle)) - In(0.45);
                    tree.Append(Filled($"WheelItem{i}", D.ShapeTypeValues.Ellipse, ix, iy, In(0.9), In(0.9), OrbitDeckTheme.Accent,
                        textColorHex: OrbitDeckTheme.Navy, text: icons[i].Label, textSizePt: 13));
                }
                break;
            case SceneTemplate.ObjectWithReadout:
                var sx = MarginX; var sw = (In(SlideWIn) - 2 * MarginX) / Math.Max(1, icons.Count);
                for (var i = 0; i < icons.Count; i++)
                {
                    var x = sx + i * sw;
                    tree.Append(Filled($"SceneBg{i}", D.ShapeTypeValues.RoundRectangle, x + In(0.15), In(2.2), sw - In(0.3), In(3.0), OrbitDeckTheme.White));
                    tree.Append(Icon(part, icons[i].IconName, IconTint.Teal, x + sw / 2 - In(0.6), In(2.6), In(1.2)));
                    if (icons[i].Label is not null)
                        tree.Append(Filled($"Readout{i}", D.ShapeTypeValues.RoundRectangle, x + sw / 2 - In(0.6), In(4.2), In(1.2), In(0.5), OrbitDeckTheme.Navy,
                            textColorHex: OrbitDeckTheme.Accent, text: icons[i].Label, textSizePt: 14));
                }
                break;
            default: // Row
                var rx = MarginX; var rw = (In(SlideWIn) - 2 * MarginX) / Math.Max(1, icons.Count);
                for (var i = 0; i < icons.Count; i++)
                {
                    var x = rx + i * rw;
                    tree.Append(Filled($"RowCircle{i}", D.ShapeTypeValues.Ellipse, x + rw / 2 - In(0.75), In(2.6), In(1.5), In(1.5), OrbitDeckTheme.Accent));
                    tree.Append(Icon(part, icons[i].IconName, IconTint.Navy, x + rw / 2 - In(0.45), In(2.9), In(0.9)));
                    if (icons[i].Label is not null)
                        tree.Append(TextBox($"RowLabel{i}", x, In(4.3), rw, In(0.5),
                            new List<Para> { Tx(icons[i].Label!) }, 13, OrbitDeckTheme.Navy, rtl, "ctr"));
                }
                break;
        }
        if (c.Caption is not null)
            tree.Append(TextBox("Caption", MarginX, In(6.6), In(SlideWIn) - 2 * MarginX, In(0.5),
                new List<Para> { Tx(c.Caption) }, 12, OrbitDeckTheme.Slate, rtl, rtl ? "r" : "l"));
    }

    private static void RenderActivity(P.ShapeTree tree, ActivityContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        tree.Append(Filled("InstrBg", D.ShapeTypeValues.RoundRectangle, MarginX, In(1.6), In(SlideWIn) - 2 * MarginX, In(0.9), OrbitDeckTheme.Primary,
            textColorHex: OrbitDeckTheme.White, text: c.Instructions, textSizePt: 15, rtl: rtl));
        for (var i = 0; i < c.Steps.Count; i++)
        {
            var y = In(2.8) + i * In(0.8);
            tree.Append(Filled($"StepNum{i}", D.ShapeTypeValues.Ellipse, MarginX, y, In(0.5), In(0.5), OrbitDeckTheme.Accent,
                textColorHex: OrbitDeckTheme.Navy, text: (i + 1).ToString(), textSizePt: 14));
            tree.Append(TextBox($"StepText{i}", MarginX + In(0.65), y + In(0.02), In(SlideWIn) - 2 * MarginX - In(0.65), In(0.6),
                new List<Para> { Tx(c.Steps[i]) }, 13, OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
        }
    }

    private static void RenderAssessment(P.ShapeTree tree, AssessmentContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        for (var i = 0; i < c.Questions.Count; i++)
        {
            var y = In(1.7) + i * In(0.95);
            tree.Append(Filled($"QNum{i}", D.ShapeTypeValues.Ellipse, MarginX, y, In(0.55), In(0.55), OrbitDeckTheme.Primary,
                textColorHex: OrbitDeckTheme.White, text: (i + 1).ToString(), textSizePt: 15));
            tree.Append(TextBox($"QText{i}", MarginX + In(0.75), y + In(0.02), In(SlideWIn) - 2 * MarginX - In(0.75), In(0.85),
                new List<Para> { Tx(c.Questions[i].Text) }, 15, OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
        }
    }

    private static void RenderSummary(P.ShapeTree tree, SummaryContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, true);
        for (var i = 0; i < c.Points.Count; i++)
        {
            var y = In(1.8) + i * In(1.0);
            tree.Append(Filled($"SumDot{i}", D.ShapeTypeValues.Ellipse, MarginX, y + In(0.08), In(0.25), In(0.25), OrbitDeckTheme.Accent));
            tree.Append(TextBox($"SumText{i}", MarginX + In(0.5), y, In(SlideWIn) - 2 * MarginX - In(0.5), In(0.8),
                new List<Para> { Tx(c.Points[i]) }, 17, OrbitDeckTheme.White, rtl, rtl ? "r" : "l"));
        }
    }

    private static void RenderQuestion(P.ShapeTree tree, QuestionContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        var width = In(SlideWIn) - 2 * MarginX;
        tree.Append(Filled("QuestionBox", D.ShapeTypeValues.RoundRectangle, MarginX, In(1.6), width, In(1.9), OrbitDeckTheme.White,
            textColorHex: OrbitDeckTheme.Navy, text: c.Text, textSizePt: c.Text.Length <= 160 ? 22 : 17, rtl: rtl));
        if (c.Options.Count == 0)
        {
            tree.Append(Filled("AnswerLine1", D.ShapeTypeValues.Rectangle, MarginX, In(4.7), width, In(0.03), OrbitDeckTheme.Slate));
            tree.Append(Filled("AnswerLine2", D.ShapeTypeValues.Rectangle, MarginX, In(5.6), width, In(0.03), OrbitDeckTheme.Slate));
            return;
        }
        for (var i = 0; i < c.Options.Count; i++)
            tree.Append(Filled($"Option{i}", D.ShapeTypeValues.RoundRectangle, MarginX, In(3.75) + i * In(0.85), width, In(0.72), OrbitDeckTheme.Primary,
                textColorHex: OrbitDeckTheme.White, text: c.Options[i], textSizePt: c.Options[i].Length <= 90 ? 17 : 13, rtl: rtl));
    }

    /// <summary>One object on a surface (or above the ground) with labelled arrows. Directions are physical, so they are the same in both languages.</summary>
    private static void RenderDiagram(P.ShapeTree tree, DiagramContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        void Label(string name, long x, long y, long w, string text, string color) =>
            tree.Append(TextBox(name, x, y, w, In(0.45), new List<Para> { Tx(text, bold: true) }, 16, color, rtl, "ctr"));
        void Arrow(string name, D.ShapeTypeValues shape, long x, long y, long w, long h, string color) => tree.Append(Filled(name, shape, x, y, w, h, color));
        void Object(string name, long x, long y, string fill, string text) =>
            tree.Append(Filled(name, D.ShapeTypeValues.Rectangle, x, y, In(2.4), In(1.5), fill, textColorHex: OrbitDeckTheme.White, text: text, textSizePt: 18, rtl: rtl));
        tree.Append(Filled("Surface", D.ShapeTypeValues.Rectangle, In(1.2), In(5.5), In(10.9), In(0.08), OrbitDeckTheme.Slate));
        switch (c.Kind)
        {
            case DiagramKind.Weight:
                Object("Object", In(5.45), In(1.7), OrbitDeckTheme.Primary, c.Body);
                Arrow("WeightArrow", D.ShapeTypeValues.DownArrow, In(6.35), In(3.2), In(0.6), In(1.7), OrbitDeckTheme.Coral);
                Label("WeightLabel", In(7.1), In(3.8), In(4.6), c.Main, OrbitDeckTheme.Coral);
                break;
            case DiagramKind.NetForce:
                Object("Object", In(3.2), In(4.0), OrbitDeckTheme.Primary, c.Body);
                Arrow("ForceArrow", D.ShapeTypeValues.RightArrow, In(5.6), In(4.45), In(3.4), In(0.6), OrbitDeckTheme.Coral);
                Label("ForceLabel", In(5.6), In(3.95), In(5.2), c.Main, OrbitDeckTheme.Coral);
                Arrow("AccelerationArrow", D.ShapeTypeValues.RightArrow, In(3.3), In(3.2), In(2.2), In(0.45), OrbitDeckTheme.PrimaryDark);
                Label("AccelerationLabel", In(2.0), In(2.7), In(4.8), c.Second, OrbitDeckTheme.PrimaryDark);
                break;
            default: // Work and Speed: the object at its start and at its end, with the distance between them.
                Object("Start", In(1.5), In(4.0), OrbitDeckTheme.Primary, c.Body);
                Object("End", In(9.4), In(4.0), OrbitDeckTheme.Accent, "");
                if (c.Kind == DiagramKind.Work)
                {
                    Arrow("ForceArrow", D.ShapeTypeValues.RightArrow, In(3.9), In(4.45), In(2.6), In(0.6), OrbitDeckTheme.Coral);
                    Label("ForceLabel", In(3.9), In(3.95), In(4.4), c.Main, OrbitDeckTheme.Coral);
                }
                else
                {
                    Arrow("VelocityArrow", D.ShapeTypeValues.RightArrow, In(1.6), In(3.3), In(2.2), In(0.45), OrbitDeckTheme.PrimaryDark);
                    Label("VelocityLabel", In(1.2), In(2.8), In(4.4), c.Main, OrbitDeckTheme.PrimaryDark);
                }
                Arrow("DistanceArrow", D.ShapeTypeValues.LeftRightArrow, In(2.7), In(5.7), In(7.9), In(0.35), OrbitDeckTheme.Navy);
                Label("DistanceLabel", In(3.9), In(6.05), In(5.5), c.Second, OrbitDeckTheme.Navy);
                break;
        }
        tree.Append(TextBox("Caption", MarginX, In(6.55), In(SlideWIn) - 2 * MarginX, In(0.6), new List<Para> { Tx(c.Caption) }, 14, OrbitDeckTheme.Slate, rtl, rtl ? "r" : "l"));
    }

    private static void RenderChart(P.ShapeTree tree, SlidePart part, ChartContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        tree.Append(NativeChart.Add(part, c, In(1.6), In(1.5), In(10.1), In(4.9), rtl));
        tree.Append(TextBox("Caption", MarginX, In(6.55), In(SlideWIn) - 2 * MarginX, In(0.6), new List<Para> { Tx(c.Caption) }, 14, OrbitDeckTheme.Slate, rtl, rtl ? "r" : "l"));
    }

    /// <summary>Plain heading + paragraphs - see <see cref="SlideLayout.Section"/>. One paragraph per line, no
    /// bullets and no invented icon/table/step structure: the honest fallback for free-text content.</summary>
    private static void RenderSection(P.ShapeTree tree, SectionContent c, bool rtl)
    {
        Heading(tree, c.Heading, rtl, false);
        var paras = c.Paragraphs.Count == 0 ? new List<Para> { Tx("") } : c.Paragraphs.Select(p => Tx(p)).ToList();
        tree.Append(TextBox("Body", MarginX, In(1.6), In(SlideWIn) - 2 * MarginX, In(5.3), paras, 15,
            OrbitDeckTheme.Navy, rtl, rtl ? "r" : "l"));
    }

    /// <summary>Splits "V = π·r2·h" style text on a trailing digit after a variable into real superscript runs.</summary>
    private static List<Run> SplitFormulaRuns(string text)
    {
        var runs = new List<Run>();
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsLetter(text[i]) && i + 1 < text.Length && char.IsDigit(text[i + 1]) &&
                (i + 2 >= text.Length || !char.IsDigit(text[i + 2])))
            {
                runs.Add(new Run(text[i].ToString()));
                runs.Add(new Run(text[i + 1].ToString(), Superscript: true));
                i += 2;
            }
            else
            {
                var start = i;
                while (i < text.Length && !(char.IsLetter(text[i]) && i + 1 < text.Length && char.IsDigit(text[i + 1]))) i++;
                runs.Add(new Run(text[start..i]));
            }
        }
        return runs;
    }
}
