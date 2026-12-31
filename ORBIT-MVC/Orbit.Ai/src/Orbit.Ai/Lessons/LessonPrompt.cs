using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Lessons;

/// <summary>
/// The words of a structured lesson request. The schema fixes the form of the answer; these texts say what belongs in each field, because a provider may
/// enforce a schema without showing it to the model. The general source rules come from the engine's prompt builder, as for every teacher document.
/// </summary>
public static class LessonPrompt
{
    private static string Quoted(string text) => "\"" + text.Replace('"', '\'') + "\"";

    public static string Request(LessonDesign design, bool arabic)
    {
        var text = new StringBuilder();
        text.AppendLine($"Write a complete {design.Minutes}-minute lesson about {Quoted(design.Topic)} as ONE JSON object with exactly the fields below. No text before or after it.");
        if (design.Unit is { Length: > 0 }) text.AppendLine($"Unit (the teacher's wording): {Quoted(design.Unit)}.");
        text.AppendLine($"Write every text in {(arabic ? "Arabic" : "English")}, except field names, keys, symbols, formulas and units. Never write [S1] or another marker inside a text: the source is given as a number.");
        text.AppendLine("Use only what the sources say, with their own terms. Leave an optional list empty ([]) when the sources have nothing for it; never write that something is missing.");
        text.AppendLine("Every \"source\" object is {\"source\": n, \"quote\": q}: n is the number of the source [Sn] that states the fact, q is the ONE sentence of it that states the fact, copied word for word. Without such a sentence use 0 and \"\".");
        text.AppendLine("FIELDS");
        foreach (var (_, rule) in FieldRules(design)) text.AppendLine(rule);
        if (design.Wish is { Length: > 0 }) text.AppendLine($"The teacher also asks (style and emphasis only; never beyond the sources): {Quoted(design.Wish)}");
        return text.ToString().TrimEnd();
    }

    /// <summary>
    /// What belongs in each field, with the lists of the answer it is about. The first request sends all of them. A correction sends those of the parts it
    /// corrects: a model that no longer sees them copies a source sentence into an example or an activity, answer included.
    /// </summary>
    private static List<(string[] Lists, string Text)> FieldRules(LessonDesign design)
    {
        var rules = new List<(string[], string)>();
        var text = new StringBuilder();
        void Rule(params string[] lists) { rules.Add((lists, text.ToString())); text.Clear(); }
        text.Append($"sourcesCoverTopic: true when the sources really teach this topic{(design.CustomTitle ? " (the teacher typed the title, so check this carefully)" : "")}; otherwise false with all lists empty.");
        Rule();
        text.Append("objectives: 2 to 4. key \"O1\", \"O2\" ...; text: a measurable aim that starts with an action verb, one aim that a written question can check; what students do with their hands belongs to the activity. Other parts name the objectives they serve by these keys.");
        Rule("objectives");
        text.Append("priorKnowledge: 2 facts the students already know. summary: 2 to 4 short statements. Both like explanations.");
        Rule("priorKnowledge", "summary");
        text.Append("explanations: 2 to 5, the teaching text itself for the students, each one idea explained in one to three sentences, never a note about what to explain.");
        Rule("explanations", "priorKnowledge", "summary");
        text.Append("definitions: one for each important term, without the term repeated in meaning. Define a quantity by what it is, never as another quantity.");
        Rule("definitions");
        text.Append("rules: laws or rules in words, with the condition the source gives. formulas: only relations a source prints, exactly as printed, with every symbol, its quantity and its unit.");
        Rule("rules", "formulas");
        text.Append("examples: 1 worked example whose facts and values a source prints. It uses a rule or an idea of the lesson on one case (a value, a word, a sentence, an observation); it never asks what a text tells. given: only the situation and its values, never the result or anything the question asks for. question: one question that ends with a question mark. " +
            "steps: 2 to 4 full sentences; a calculation shows the relation, then the values with units, then the result. answer: one sentence. In given, steps and answer, source is the number of the source that prints that sentence's fact, or 0 for a step that is worked out.");
        Rule("examples");
        text.Append("misconceptions: a wrong idea a source warns about, and the right one. applications: 1 or 2 situations from daily life, other than the example and the activity." + (design.Diagrams ? " diagrams: 2 pictures the teacher can draw, in words." : " diagrams: []."));
        Rule("misconceptions", "applications", "diagrams");
        text.Append("activities: 1 safe practical activity with common materials, ").Append(design.InvestigatesFirst ? "an investigation the students do before the idea is explained, so its question does not give the answer. "
            : design.ExplainsFirst ? "guided practice of the explained idea. " : "in the way of the strategy. ");
        text.Append("question: one that the steps can answer. " + (design.Predicts ? "prediction: a question about what they expect in exactly this activity. " : "prediction: \"\". ") + "steps: 3 to 5 plain texts (no objects), instructions to the students that start with a verb, without a number or a mark in front, with every measurement of the source's activity; when a source gives a safety rule for the activity, one step states it. measures: true only when the students measure or count something in an experiment, never for a game, a craft or practice; " +
            "then independent is the one thing they change, dependent what they measure, controlled what they keep the same, and resultsColumns the empty columns of their table (name and unit): one for every independent and dependent variable and for every value a step measures. Otherwise false and these four lists are []. " +
            "analysis: 2 questions about their results. conclusion: the rule the activity is about, as a source states it, with its source; never a result, because the activity was not done yet. outcome: what the students can do afterwards.");
        Rule("activities");
        text.Append("phases: one for each of ").Append(string.Join("; ", design.Phases.Select((x, i) => $"{LessonDesign.Letter(i)} = {x.Name} ({x.Minutes} minutes)")));
        text.Append($". teacher and students: what each does in that phase about this content, in the way of {string.Join(", ", design.Strategies)}; each starts with an action verb, under 25 words, never the same text. ");
        text.Append(design.InvestigatesFirst ? "No phase before or during the investigation states the rule or the answer." : "");
        Rule("phases");
        text.Append("support: one part of each kind: Resources (materials, separated by commas" + (design.AvailableResources is { Length: > 0 } ? $"; only {Quoted(design.AvailableResources)} and the textbook" : "") +
            "), Support (a step for students who find it difficult), Extension (for advanced students), Check (how understanding is checked)" + (design.Homework ? ", Homework (two short tasks)." : "."));
        Rule("support");
        text.Append("questions: at least one for each objective, MC and SHORT mixed. objective: its key. A question makes the student do what the verb of its objective says: \"calculate\" needs a problem with its values and units, other values than the source prints, and a number as the answer; \"balance\" gives an equation that is not balanced yet; \"compare\" needs a difference; \"apply\" a new case; \"explain\" a why or how. Asking for a definition, a name, a unit or a relation only checks an objective to know it. " +
            "The answer is stated by the source of the question, or follows from a relation it prints. MC: three options with different meanings, answer is one of them word for word. " +
            "SHORT: options [], answer in a few words of the source, or the number with its unit. hint: a help that does not contain the answer.");
        Rule("questions");
        return rules;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    /// <summary>The request that corrects only the failed parts: each with its id, what is wrong, and its present content.</summary>
    public static string Correction(LessonDesign design, IReadOnlyList<GeneratedItem> items, IReadOnlyList<ItemProblem> problems, bool arabic)
    {
        var text = new StringBuilder();
        text.AppendLine($"Some parts of a lesson about {Quoted(design.Topic)} failed ORBIT's checks. Correct ONLY these parts and return ONE JSON object: for each list below, the corrected parts with the same \"id\" and all their fields.");
        text.AppendLine($"Write texts in {(arabic ? "Arabic" : "English")}, without [S#] markers. State each fact as a source does, with its number in source and its sentence copied word for word in quote. " +
            "Write a number or a formula only when a source prints it, or when a calculation shows how it was worked out. Change only what is wrong, and keep every step, material, variable and table column that is not wrong.");
        text.AppendLine("Every corrected part must still follow the rules of its fields. An example never becomes a copied sentence that holds its own answer, and the steps of an activity stay instructions to the students.");
        var lists = items.Select(x => GeneratedLessonReader.ListOf(x.Id)).ToHashSet();
        foreach (var (_, rule) in FieldRules(design).Where(x => x.Lists.Any(lists.Contains))) text.AppendLine(rule);
        foreach (var list in items.GroupBy(x => GeneratedLessonReader.ListOf(x.Id)))
        {
            text.AppendLine($"{list.Key}:");
            foreach (var item in list)
            {
                text.Append("- PROBLEM: ").AppendLine(string.Join("; ", problems.Where(x => x.ItemId == item.Id).Select(x => x.Detail).Distinct()));
                var json = (JsonObject)JsonSerializer.SerializeToNode(item, item.GetType(), Json)!;
                foreach (var own in new[] { "evidence", "kind" }) if (own != "kind" || item is GeneratedStatement) json.Remove(own);
                text.Append("  PART: ").AppendLine(json.ToJsonString(Json));
            }
        }
        text.Append(LessonContentCheck.Advice(problems.Where(x => items.Any(y => y.Id == x.ItemId)).Select(x => x.Detail), false));
        return text.ToString().TrimEnd();
    }
}
