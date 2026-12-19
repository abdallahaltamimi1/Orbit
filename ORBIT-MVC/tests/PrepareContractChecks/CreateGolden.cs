using System.Security.Cryptography;
using System.Text;
using Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The Create Lesson request contract, pinned. Each case's instruction text is hashed; the hashes were captured from the code at
/// commit 2eef122 (before Step 2 touched TeacherLessonOptions), so any change to what a Create request sends fails here.
/// </summary>
static class CreateGolden
{
    public static readonly (string Name, TeacherStudioInput Input)[] Cases =
    [
        ("create-en-recommend", new() { Topic = "Newton's second law", Language = "en", Workflow = "Create", Strategy = "recommend" }),
        ("create-ar-recommend", new() { Topic = "قانون نيوتن الثاني", Language = "ar", Workflow = "Create", Strategy = "recommend" }),
        ("create-en-strategies", new() { Topic = "Force", Language = "en", Workflow = "Create", Strategy = "coop,brain", CustomStrategy = "Jigsaw", DurationMinutes = 50 }),
        ("create-en-components", new() { Topic = "Force", Language = "en", Workflow = "Create", Strategy = "inq",
            Components = ["base", "illustrations", "homework", "video"] }),
        ("create-ar-custom", new() { Topic = "الطاقة الحركية", Language = "ar", Workflow = "Create", Strategy = "pbl", LessonSource = "Custom", UnitTitle = "الطاقة" }),
        ("create-en-wish", new() { Topic = "Speed", Language = "en", Workflow = "Create", Strategy = "direct",
            Instructions = "Use examples from sport and keep the vocabulary simple for grade 9 learners." }),
        ("create-en-long-wish", new() { Topic = new string('t', 190), Language = "en", Workflow = "Create", Strategy = "coop,brain,inq,pbl,disc,direct",
            CustomStrategy = new string('c', 100), Instructions = new string('w', 500), LessonSource = "Custom", UnitTitle = new string('u', 150),
            Components = ["base", "illustrations", "homework", "video"] }),
    ];

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
