using Orbit.Ai.Abstractions;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;

/// <summary>Kinds of questions that ORBIT decides itself. Every right key has a wrong one beside it, and no wrong key may ever be confirmed.</summary>
internal static class AnswerRuleChecks
{
    private const string Algebra = "The variable is a letter, the coefficient is the number in front of the variable and the constant is a number without a variable. Solve 5x + 2 = 17 by doing the same on both sides.";
    private const string Rate = "Only about 20% of the heat in one tank passes to the next tank. If the boiler stores 500 kJ, about 100 kJ passes to the pipes and about 20 kJ passes to the radiators. The rest of the heat is lost to the air.";
    private const string Forms = "To make the plural of a noun, we add -s. For example, cat becomes cats. If the noun ends in -y, we change it, so city becomes cities.\nIrregular nouns\nIrregular nouns have their own plural. Mouse becomes mice.";
    private const string Verbs = "We use was with he. For example: He was tired. The correct sentence is \"He did not run home\".";
    private const string Grammar = "في جملة «قرأَ الولدُ» الفعل هو قرأَ. في جملة «قرأَ الولدُ» الفاعل هو الولدُ.";

    public static void Run(Action<bool, string> check)
    {
        // passage | question | options or empty | key | independent answer | expected
        foreach (var (passage, prompt, options, key, given, confirmed) in new (string, string, string[], string, string, bool)[]
        {
            (Algebra, "What is the coefficient in 7x - 4 = 10?", ["7", "-4", "10"], "1", "7", true),
            (Algebra, "What is the coefficient in 7x - 4 = 10?", ["7", "-4", "10"], "2", "-4", false),
            (Algebra, "What is the constant in 7x - 4 = 10?", [], "-4", "-4", true),
            (Algebra, "What is the constant in 7x - 4 = 10?", [], "4", "4", false),
            (Algebra, "What are the variable, the coefficient and the constant in 7x - 4 = 10?", ["x, 7, -4", "7, x, -4", "x, -4, 7"], "1", "x, 7, -4", true),
            (Algebra, "Is x = 2 a solution of 7x - 4 = 10?", ["Yes", "No", "It cannot be known"], "1", "Yes", true),
            (Algebra, "Is x = 3 a solution of 7x - 4 = 10?", ["Yes", "No", "It cannot be known"], "1", "Yes", false),
            (Algebra, "Is x = 3 a solution of 7x - 4 = 10?", [], "No", "No", true),
            (Rate, "If the boiler stores 2000 kJ, how much heat passes to the pipes?", ["400 kJ", "80 kJ", "2000 kJ"], "1", "400 kJ", true),
            (Rate, "If the boiler stores 2000 kJ, how much heat passes to the radiators?", [], "80 kJ", "About 80 kJ passes to the radiators.", true),
            (Rate, "If the boiler stores 2000 kJ, how much heat passes to the radiators?", [], "400 kJ", "400 kJ", false),
            (Rate, "If the boiler stores 2000 kJ, how much heat is lost before the pipes?", [], "400 kJ", "400 kJ", false),
            (Rate, "If the pipes store 2000 kJ, how much heat passes to the radiators?", [], "80 kJ", "80 kJ", false),
            (Forms, "What is the plural of city?", [], "cities", "cities", true),
            (Forms, "What is the plural of mouse?", ["mouses", "mice", "mouse"], "2", "mice", true),
            (Forms, "What is the plural of city?", [], "citys", "citys", false),
            (Forms, "What is the singular of mouse?", [], "mice", "mice", false),
            (Forms, "What is the plural of city?", [], "cities", "city becomes cities", true),
            (Forms, "What is the plural of city?", [], "cities", "cat becomes cats", false),
            (Verbs, "Which sentence uses was correctly?", ["He was at home.", "They was at home.", "I were at home."], "1", "He was at home.", false),
            (Grammar, "ما الفاعل في جملة «قرأَ الولدُ»؟", ["الولدُ", "قرأَ", "الجملة"], "1", "الولدُ", true),
            (Grammar, "ما الفاعل في جملة «قرأَ الولدُ»؟", ["الولدُ", "قرأَ", "الجملة"], "2", "قرأَ", false),
            (Grammar, "ما الفاعل في جملة «قرأَ الولدُ»؟", [], "الولدَ", "الولدَ", false),
            ("A pump with a larger pipe lets a smaller pressure build when the flow is the same.", "What happens when the pipe of a pump is larger at the same flow?", ["A smaller pressure builds.", "A larger pressure builds.", "The pressure stays the same."], "1", "A pump with a larger pipe lets a smaller pressure build when the flow is the same.", true),
            ("A pump with a larger pipe lets a smaller pressure build when the flow is the same.", "What happens when the pipe of a pump is larger at the same flow?", ["A smaller pressure builds.", "A larger pressure builds.", "The pressure stays the same."], "2", "A larger pressure builds.", false),
            ("A thicker wire has a smaller resistance.", "What does a thicker wire have?", ["A larger resistance", "A smaller resistance", "No resistance"], "2", "The thicker wire has a smaller resistance than a thin one", true)
        })
        {
            var question = new LearningQuestion(1, options.Length > 0 ? "MC" : "SHORT", prompt, [.. options], key, "", "");
            var judged = AnswerValidators.Check(question, [passage], false);
            var result = judged.Result switch
            {
                NumericKeyResult.Proven => true,
                NumericKeyResult.Wrong => false,
                _ => judged.Doubt is null && TeacherKeyCheck.Check(question, new AiAnswer(AnswerStatus.Grounded, given + " [S1]", [new("S1", "book", "Book", 1, 1, 1, null, "", true) { Passage = passage }], "en", null, TimeSpan.Zero, "", 1, [])).Result == TeacherKeyCheck.Confirmed
            };
            check(result == confirmed, $"{(confirmed ? "confirmed" : "not confirmed")}: {prompt} {key} ({judged.Result})");
        }

        // A quoted sentence is in the explanation the teacher sees, also when it was set aside to compare the rest.
        var about = TeacherKeyCheck.Check(new LearningQuestion(1, "SHORT", "ما الفاعل في جملة «قرأَ الولدُ»؟", [], "الولدُ", "", ""), new AiAnswer(AnswerStatus.Grounded, "الولدُ [S1]", [new("S1", "book", "Book", 1, 1, 1, null, "", true) { Passage = Grammar }], "ar", null, TimeSpan.Zero, "", 1, []));
        check(about.Evidence?.Contains("«قرأَ الولدُ»") == true, $"the evidence is printed whole ({about.Evidence})");

        // The model's own objective number is not trusted.
        string[] aims = ["Name the organ that makes seeds.", "Match each leaf with its tree by shape and edge.", "Calculate the number of seeds in a field."];
        int Belongs(int claimed, string prompt, string key) => Orbit.Web.Ai.TeacherStudio.Planning.PreparationFromLesson.BelongsTo(aims, "Plants", claimed, new LearningQuestion(1, "SHORT", prompt, [], key, "", ""), ["The flower makes seeds."]);
        check(Belongs(2, "Which organ makes seeds?", "the flower") == 1, "a question that only speaks about another objective is not counted for the claimed one");
        check(Belongs(2, "Which tree has a round leaf?", "the poplar") == 2, "a question with words of its objective stays there");
        check(Belongs(2, "What is green?", "moss") == 2, "a question with words of no objective stays where it was written for");
        check(Belongs(3, "A plant has 12 pods with 5 kg each. What organ mass is that?", "60 kg") == 3, "a calculation stays with its calculating objective");

        // The place of the right option: always the same for one question, spread over the places, and the key still names the same option.
        var places = new int[3];
        for (var i = 0; i < 60; i++)
        {
            var question = new LearningQuestion(1, "MC", $"Question number {i} about topic {i * 7}?", ["right", "wrong", "other"], "1", "", "");
            var (first, second) = (TeacherStudioService.ToTeacherQuestion(question, "", false), TeacherStudioService.ToTeacherQuestion(question, "", false));
            var place = int.Parse(first.Answer) - 1;
            check(first.Options[place] == "right" && first.Options.SequenceEqual(second.Options) && first.Options.Count == 3, $"the key names the same option after mixing ({i})");
            places[place]++;
        }
        check(places.All(x => x >= 8), $"the right option stands in every place [{string.Join(", ", places)}]");
        check(TeacherStudioService.ToTeacherQuestion(new LearningQuestion(1, "MC", "Which?", ["a", "b", "all of the above"], "3", "", ""), "", false) is { Answer: "3" } kept && kept.Options[2] == "all of the above", "options that speak about the others stay in place");
    }
}
