using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>One text in both lesson languages.</summary>
public sealed record TutorPhrase(string Ar, string En)
{
    public string In(bool arabic) => arabic ? Ar : En;
}

/// <summary>A concrete example, and a question about the same point in a different situation.</summary>
public sealed record TutorCase(TutorPhrase Example, TutorPhrase Question, TutorPhrase Expected, TutorPhrase Hint);

/// <summary>
/// One exact point of a lesson that students often misunderstand. Newton's third law alone has five: the size of the two forces, the two
/// bodies, the direction, "they cancel", and the different accelerations. A wrong idea about one point is checked again on that point only.
/// ORBIT writes the situations below itself. They are used only when the verified text of the session states <see cref="Rule"/> with a source.
/// All patterns are matched against ArabicText.Normalize(text): أ -> ا, ة -> ه, ى -> ي, ؤ -> و, no diacritics, Latin lower-case.
/// </summary>
public sealed record TutorPoint(string Id, TutorPhrase Wrong, TutorPhrase Right, Regex Rule, TutorCase[] Cases)
{
    /// <summary>The lesson this point belongs to. Null for a point that is found through its two quantities (<see cref="Constant"/>).</summary>
    public Regex? Topic { get; init; }
    /// <summary>What a question about this point asks for.</summary>
    public Regex? Asks { get; init; }
    /// <summary>What a wrong answer about this point says.</summary>
    public Regex? Says { get; init; }
    /// <summary>For a relation between quantities: the relation and the quantity that stays constant.</summary>
    public (string Relation, string Constant)? Quantities { get; init; }

    public static TutorPoint? Find(string? id) => id is null ? null : All.FirstOrDefault(p => p.Id == id);
    public static TutorPoint? For(TutorIdea? idea) => idea is null ? null : All.FirstOrDefault(p => p.Quantities is { } q && q.Relation == idea.Relation && q.Constant == idea.Constant);

    /// <summary>The point of a recorded wrong idea. An older session has no stored point, so it is read from the question again.</summary>
    public static TutorPoint? For(TutorConcept concept, TutorMisconception wrong) =>
        Find(wrong.Point) ?? (wrong.Relation is not null ? null : OfQuestion(concept.Subject, wrong.Question, wrong.Expected).FirstOrDefault());

    /// <summary>The points of a lesson, by its name.</summary>
    public static IEnumerable<TutorPoint> OfLesson(string topic) => All.Where(p => p.Topic?.IsMatch(Normal(topic)) == true);

    /// <summary>The point that the student's own words are about, or null.</summary>
    public static TutorPoint? OfAnswer(string topic, string question, string given)
    {
        var (lesson, words) = (Normal(topic + " " + question), Normal(given));
        return All.FirstOrDefault(p => p.Topic?.IsMatch(lesson) == true && p.Says!.IsMatch(words));
    }

    /// <summary>The points a question asks about. The question's own words decide; its answer is read only when they name no point.</summary>
    public static List<TutorPoint> OfQuestion(string topic, string question, string expected)
    {
        var lesson = Normal(topic + " " + question + " " + expected);
        var possible = All.Where(p => p.Topic?.IsMatch(lesson) == true).ToList();
        List<TutorPoint> Asked(string text) => possible.Where(p => p.Asks!.IsMatch(Normal(text))).ToList();
        if (Asked(question) is { Count: > 0 } asked) return asked;
        if (Asked(expected) is { Count: > 0 } answered) return answered;
        return For(TutorIdea.Detect(question, expected)) is { } point ? [point] : [];
    }

    /// <summary>Whether a text states the scientific rule of this point.</summary>
    public bool States(string text) => Rule.IsMatch(Normal(text));

    private static string Normal(string text) => ArabicText.Normalize(TutorText.Clean(text));
    private static Regex Rx(string pattern) => new(pattern, RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static TutorPhrase T(string ar, string en) => new(ar, en);

    private static readonly Regex ThirdLaw = Rx(@"الثالث|رد\s+(?:ال)?فعل|تصادم|اصطد|third\s+law|reaction|collision|collid");
    private static readonly Regex FirstLaw = Rx(@"القانون\s+الاول|نيوتن\s+الاول|قصور|first\s+law|inertia");

    public static readonly TutorPoint[] All =
    [
        // ---- Newton's third law -------------------------------------------------------------------------------------------------------
        new("third-size",
            T("الجسم الأكبر كتلة يؤثر بقوة أكبر في الجسم الأقل كتلة.", "The object with the larger mass exerts a larger force on the object with the smaller mass."),
            T("القوتان متساويتان في المقدار مهما اختلفت كتلتا الجسمين.", "The two forces are equal in size, however different the two masses are."),
            Rx(@"مساو.{0,15}مقدار|متساوي.{0,15}مقدار|المقدار\s+نفسه|equal\s+in\s+(?:size|magnitude)|same\s+(?:size|magnitude)"),
            [
                new(T("تصطدم شاحنة محملة بسيارة صغيرة. الشاحنة تدفع السيارة، والسيارة تدفع الشاحنة بقوة لها المقدار نفسه. تتأثر حركة السيارة أكثر لأن كتلتها أقل، لا لأن القوة التي تؤثر فيها أكبر.",
                      "A loaded truck hits a small car. The truck pushes the car, and the car pushes the truck with a force of the same size. The motion of the car changes more because its mass is smaller, not because the force on it is larger."),
                    T("تصطدم كرة بولينج ثقيلة بكرة تنس خفيفة. كيف يقارن مقدار القوة التي تؤثر بها كرة البولينج في كرة التنس بمقدار القوة التي تؤثر بها كرة التنس في كرة البولينج؟",
                      "A heavy bowling ball hits a light tennis ball. How does the size of the force of the bowling ball on the tennis ball compare with the size of the force of the tennis ball on the bowling ball?"),
                    T("القوتان متساويتان في المقدار، مع أن كتلتي الكرتين مختلفتان.", "The two forces are equal in size, although the masses of the balls are different."),
                    T("هل يعتمد مقدار إحدى القوتين على أن صاحبها أثقل؟", "Does the size of one of the forces depend on which ball is heavier?")),
                new(T("يقف أب وطفله على الجليد بأحذية التزلج، ويدفع الأب يدي الطفل. في اللحظة نفسها تدفع يدا الطفل الأب بقوة لها المقدار نفسه، مع أن كتلة الأب أكبر بكثير.",
                      "A father and his child stand on ice with skates, and the father pushes the child's hands. At the same moment the child's hands push the father with a force of the same size, although the father's mass is much larger."),
                    T("تصطدم عربة تسوق مملوءة بعربة تسوق فارغة. ماذا تقول عن مقدار القوة التي تؤثر في العربة الفارغة ومقدار القوة التي تؤثر في العربة المملوءة؟",
                      "A full shopping trolley hits an empty one. What can you say about the size of the force on the empty trolley and the size of the force on the full trolley?"),
                    T("القوة المؤثرة في العربة الفارغة والقوة المؤثرة في العربة المملوءة متساويتان في المقدار.", "The force on the empty trolley and the force on the full trolley are equal in size."),
                    T("القوتان زوج واحد من فعل ورد فعل. ماذا يقول القانون عن مقداريهما؟", "The two forces are one action and reaction pair. What does the law say about their sizes?")),
                new(T("تركل لاعبة كرة قدم. تؤثر قدمها في الكرة بقوة، وتؤثر الكرة في قدمها بقوة لها المقدار نفسه. لذلك تشعر اللاعبة بالضربة في قدمها مع أن الكرة خفيفة.",
                      "A player kicks a football. Her foot exerts a force on the ball, and the ball exerts a force of the same size on her foot. That is why she feels the kick in her foot although the ball is light."),
                    T("تلامس سفينة كبيرة قاربًا صغيرًا في الميناء فيتدافعان. هل مقدار القوة التي تؤثر بها السفينة في القارب أكبر من مقدار القوة التي يؤثر بها القارب في السفينة أم أصغر أم مساوٍ له؟",
                      "A large ship touches a small boat in the harbour and they push each other. Is the size of the force of the ship on the boat larger than, smaller than or equal to the size of the force of the boat on the ship?"),
                    T("مقدار القوتين متساوٍ، لأنهما فعل ورد فعل.", "The two forces are equal in size, because they are an action and its reaction."),
                    T("فكر في القوتين، لا في حجم السفينة وحجم القارب.", "Think of the two forces, not of the sizes of the ship and the boat."))
            ])
        {
            Topic = ThirdLaw,
            Asks = Rx(@"مقدار|متساوي|(?:قوه|قوته|قوتها)\s+(?:اكبر|اقوي|اقل)|اكبر\s+(?:ال)?قوه|تساوي\s+قوه|equal|magnitude|\bsize|(?:larger|greater|bigger|stronger|smaller)\s+force"),
            Says = Rx(@"^(?!.*(?:تلغي|يلغي|cancel|اتجاه|direction|جسم\s+واحد|نفس\s+الجسم|same\s+(?:object|body)))(?=.*(?:قو(?:ه|ت|ي)|تدفع|يدفع|يضرب|تضرب|force|push|\bhit|pull))" +
                      @"(?=.*(?:اكبر|اكثر|اقل|اصغر|اضعف|اقوي|اشد|تختلف|مختلف|غير\s+متساوي|ليس\S*\s+متساوي|bigger|larger|greater|\bmore|\bless|smaller|stronger|weaker|harder|unequal|not\s+equal|differ))")
        },
        new("third-bodies",
            T("قوتا الفعل ورد الفعل تؤثران في الجسم نفسه.", "The action and the reaction act on the same object."),
            T("تؤثر قوتا الفعل ورد الفعل في جسمين مختلفين.", "The action and the reaction act on two different objects."),
            Rx(@"جسمين\s+مختلفين|جسم\s+مختلف|(?:two\s+)?different\s+(?:objects?|bod(?:y|ies))"),
            [
                new(T("تضرب مطرقة مسمارًا. القوة الأولى تؤثر في المسمار فيدخل في الخشب، والقوة الثانية تؤثر في المطرقة فتتوقف. لكل قوة جسم مختلف.",
                      "A hammer hits a nail. The first force acts on the nail and it goes into the wood; the second force acts on the hammer and it stops. Each force has a different object."),
                    T("تركل لاعبة كرة، والقوة الأولى هي قوة قدمها في الكرة. في أي شيء تؤثر قوة رد الفعل؟", "A player kicks a ball, and the first force is the force of her foot on the ball. On what does the reaction act?"),
                    T("تؤثر قوة رد الفعل في قدم اللاعبة، لأن الكرة هي التي تؤثر بها.", "The reaction acts on the player's foot, because the ball exerts it."),
                    T("من الذي تدفعه الكرة؟", "What does the ball push?")),
                new(T("يدفع مجدّف الماء بمجدافه، فيدفع الماء المجداف. القوة الأولى تؤثر في الماء، والثانية في المجداف.", "A rower pushes the water with an oar, and the water pushes the oar. The first force acts on the water, the second on the oar."),
                    T("تدفع يدك بابًا ثقيلًا. قوة الفعل تؤثر في الباب، ففي ماذا تؤثر قوة رد الفعل؟", "Your hand pushes a heavy door. The action acts on the door, so on what does the reaction act?"),
                    T("تؤثر قوة رد الفعل في اليد، لأن الباب هو الذي يدفعها.", "The reaction acts on the hand, because the door pushes it."),
                    T("ماذا تشعر به يدك عندما تدفع الباب؟", "What does your hand feel when you push the door?"))
            ])
        {
            Topic = ThirdLaw,
            Asks = Rx(@"جسم\s+واحد|جسمين\s+مختلفين|جسم\s+مختلف|نفس\s+الجسم|الجسم\s+نفسه|توثر\s+قوه\s+رد\s+الفعل|different\s+(?:objects?|bod(?:y|ies))|same\s+(?:object|body)|one\s+object|does\s+the\s+reaction\s+act"),
            Says = Rx(@"جسم\s+واحد|نفس\s+الجسم|الجسم\s+نفسه|same\s+(?:object|body|thing)|one\s+(?:object|body)")
        },
        new("third-direction",
            T("قوتا الفعل ورد الفعل لهما الاتجاه نفسه.", "The action and the reaction have the same direction."),
            T("قوتا الفعل ورد الفعل متعاكستان في الاتجاه.", "The action and the reaction are opposite in direction."),
            Rx(@"(?:معاكس|متعاكس).{0,15}اتجاه|opposite\s+in\s+direction|opposite\s+direction"),
            [
                new(T("يخرج الهواء من بالون مفتوح إلى الخلف، فيدفع الهواء البالون إلى الأمام.", "Air leaves an open balloon backwards, and the air pushes the balloon forwards."),
                    T("يدفع متزلج حائطًا نحو اليمين. إلى أي جهة يدفعه الحائط؟ (قارن اتجاه القوتين.)", "A skater pushes a wall to the right. Which way does the wall push the skater? (Compare the direction of the two forces.)"),
                    T("يدفعه الحائط نحو اليسار، عكس اتجاه دفعه للحائط.", "The wall pushes the skater to the left, opposite to the direction of the skater's push."),
                    T("إلى أين سينزلق المتزلج؟", "Which way will the skater slide?")),
                new(T("يدفع صاروخ الغازات إلى الأسفل، فتدفع الغازات الصاروخ إلى الأعلى.", "A rocket pushes gases downwards, and the gases push the rocket upwards."),
                    T("تدفع مروحة قارب الهواء إلى الخلف. ما اتجاه القوة التي يؤثر بها الهواء في المروحة؟", "The fan of a boat pushes the air backwards. What is the direction of the force of the air on the fan?"),
                    T("اتجاهها إلى الأمام، عكس اتجاه القوة المؤثرة في الهواء.", "Its direction is forwards, opposite to the force on the air."),
                    T("إلى أين يتحرك القارب؟", "Which way does the boat move?"))
            ])
        { Topic = ThirdLaw, Asks = Rx(@"اتجاه|جهه|direction|which\s+way"), Says = Rx(@"اتجاه|direction|same\s+way") },
        new("third-cancel",
            T("قوتا الفعل ورد الفعل تلغي إحداهما الأخرى.", "The action and the reaction cancel each other."),
            T("لا تلغي قوة الفعل قوة رد الفعل، لأن كل قوة تؤثر في جسم مختلف.", "The action does not cancel the reaction, because each force acts on a different object."),
            Rx(@"لا\s+(?:تلغي|يلغي)|(?:not|never)\s+cancel"),
            [
                new(T("يقفز لاعب كرة سلة. تدفع قدماه الأرض، وتدفعه الأرض إلى الأعلى. القوة الأولى تؤثر في الأرض والثانية في اللاعب، لذلك لا تلغي إحداهما الأخرى ويرتفع اللاعب.",
                      "A basketball player jumps. The feet push the ground, and the ground pushes the player upwards. The first force acts on the ground and the second on the player, so they do not cancel each other and the player rises."),
                    T("تدفع مريم عربة، وتدفع العربة يد مريم بقوة مساوية. هل تلغي إحدى القوتين الأخرى؟ ولماذا؟", "Mariam pushes a trolley, and the trolley pushes her hand with an equal force. Does one force cancel the other? Why?"),
                    T("لا تلغي إحداهما الأخرى، لأن الأولى تؤثر في العربة والثانية تؤثر في يد مريم.", "They do not cancel each other, because the first acts on the trolley and the second acts on Mariam's hand."),
                    T("في أي جسم تؤثر كل قوة؟", "On which object does each force act?")),
                new(T("يجر حصان عربة فتتحرك. العربة تشد الحصان أيضًا، لكن هذه القوة تؤثر في الحصان لا في العربة، لذلك لا تلغي القوة التي تحرك العربة.",
                      "A horse pulls a cart and the cart moves. The cart also pulls the horse, but that force acts on the horse and not on the cart, so it does not cancel the force that moves the cart."),
                    T("يدفع قارب الماء إلى الخلف بمجدافه، ويدفعه الماء إلى الأمام. لماذا لا تلغي إحدى القوتين الأخرى؟", "A boat pushes the water backwards with its oar, and the water pushes the boat forwards. Why does one force not cancel the other?"),
                    T("لأن كل قوة تؤثر في جسم مختلف: الأولى في الماء والثانية في القارب.", "Because each force acts on a different object: the first on the water and the second on the boat."),
                    T("هل تؤثر القوتان في القارب معًا؟", "Do both forces act on the boat?"))
            ])
        { Topic = ThirdLaw, Asks = Rx(@"تلغي|يلغي|الغاء|cancel"), Says = Rx(@"تلغي|يلغي|تلغيان|الغاء|cancel|المحصله\s+صفر|zero\s+net") },
        new("third-acceleration",
            T("الجسمان المتصادمان يتسارعان بالقدر نفسه، أو يتسارع الأكبر كتلة أكثر.", "The two colliding objects accelerate equally, or the one with the larger mass accelerates more."),
            T("القوتان متساويتان في المقدار، لكن الجسم الأقل كتلة يتسارع أكثر.", "The two forces are equal in size, but the object with the smaller mass accelerates more."),
            Rx(@"الاقل\s+كتله\s+يتسارع\s+اكثر|smaller\s+mass\s+accelerates\s+more"),
            [
                new(T("تصطدم عربة قطار مملوءة بعربة فارغة. القوتان متساويتان في المقدار، لكن العربة الفارغة تندفع أكثر لأن كتلتها أقل.", "A full railway wagon hits an empty wagon. The two forces are equal in size, but the empty wagon shoots away more because its mass is smaller."),
                    T("تصطدم كرة ثقيلة بكرة خفيفة، والقوتان متساويتان. أي الكرتين تسارعها أكبر؟ ولماذا؟", "A heavy ball hits a light ball, and the two forces are equal. Which ball has the larger acceleration? Why?"),
                    T("تسارع الكرة الخفيفة أكبر، لأن كتلتها أقل.", "The light ball has the larger acceleration, because its mass is smaller."),
                    T("القوة نفسها تؤثر في كتلتين مختلفتين. أي الكتلتين يسهل تغيير حركتها؟", "The same force acts on two different masses. Which one is easier to set in motion?")),
                new(T("يقفز صبي من قارب صغير إلى الرصيف. يتحرك القارب الصغير إلى الخلف بوضوح، أما السفينة الكبيرة فلا تكاد تتحرك في الحالة نفسها لأن كتلتها أكبر بكثير.",
                      "A boy jumps from a small boat to the quay. The small boat clearly moves backwards, but a large ship would hardly move in the same case because its mass is much larger."),
                    T("يقف رجل وطفلة على لوحي تزلج ويتدافعان بقوتين متساويتين. من منهما تسارعه أكبر؟ ولماذا؟", "A man and a girl stand on skateboards and push each other with equal forces. Whose acceleration is larger? Why?"),
                    T("تسارع الطفلة أكبر، لأن كتلتها أقل.", "The girl's acceleration is larger, because her mass is smaller."),
                    T("ما الذي يختلف بينهما: القوة أم الكتلة؟", "What is different between them: the force or the mass?"))
            ])
        { Topic = ThirdLaw, Asks = Rx(@"تسارع|accelerat"), Says = Rx(@"تسارع|accelerat") },

        // ---- Newton's second law ------------------------------------------------------------------------------------------------------
        new("second-force",
            T("زيادة القوة المحصلة لا تزيد التسارع عندما تكون الكتلة ثابتة.", "A larger net force does not give a larger acceleration when the mass stays the same."),
            T("عندما تبقى الكتلة ثابتة يزداد التسارع كلما زادت القوة المحصلة.", "When the mass stays the same, the acceleration increases as the net force increases."),
            Rx(@"تسارع.{0,60}(?:طردي.{0,20}القوه|كلما\s+زادت\s+القوه)|(?:زادت|تزداد|ازدياد)\s+القوه.{0,60}تسارع|directly\s+proportional\s+to\s+(?:the\s+)?(?:net\s+)?force|acceleration\s+increases.{0,30}force"),
            [
                new(T("يدفع طالب كرسيًا بعجلات دفعة خفيفة، ثم يدفع الكرسي نفسه دفعة أقوى. الكتلة لم تتغير، لكن سرعة الكرسي تزداد أسرع في المرة الثانية، فتسارعه أكبر.",
                      "A student gives a chair on wheels a gentle push, then gives the same chair a stronger push. The mass did not change, but the chair gains speed faster the second time, so its acceleration is larger."),
                    T("تسحب سيارة مقطورة، ثم تسحب المقطورة نفسها بقوة محصلة أكبر. ماذا يحدث لتسارع المقطورة؟ ولماذا؟", "A car pulls a trailer, then the same trailer is pulled with a larger net force. What happens to the acceleration of the trailer? Why?"),
                    T("يزداد تسارع المقطورة، لأن القوة المحصلة زادت والكتلة لم تتغير.", "The acceleration of the trailer increases, because the net force increased and the mass did not change."),
                    T("ما الذي تغير هنا، وما الذي بقي كما هو؟", "What changed here, and what stayed the same?")),
                new(T("يضغط راكب دراجة على الدواستين بلطف فتنطلق الدراجة ببطء، ثم يضغط بقوة أكبر فتكتسب الدراجة نفسها السرعة في وقت أقصر.", "A cyclist presses the pedals gently and the bicycle starts slowly; with a larger force the same bicycle gains speed in a shorter time."),
                    T("يضرب لاعب كرة التنس نفسها مرتين، والقوة المحصلة في الضربة الثانية أقل. قارن تسارع الكرة في الضربتين مع ذكر السبب. أيهما أكبر؟", "A player hits the same tennis ball twice, and the net force is smaller the second time. Compare the acceleration of the ball in the two hits and give the reason. Which is larger?"),
                    T("تسارع الكرة أكبر في الضربة الأولى وأقل في الثانية، لأن القوة المحصلة في الأولى أكبر والكتلة هي نفسها.", "The acceleration is larger in the first hit and smaller in the second, because the net force is larger in the first and the mass is the same."),
                    T("الكرة هي نفسها. ما الذي اختلف بين الضربتين؟", "The ball is the same. What is different between the two hits?")),
                new(T("ترفع رافعة حجرًا بقوة محصلة صغيرة فيبدأ الحركة ببطء. إذا زادت القوة المحصلة على الحجر نفسه اكتسب السرعة أسرع.", "A crane lifts a stone with a small net force and it starts to move slowly. If the net force on the same stone increases, it gains speed faster."),
                    T("كان شخص واحد يدفع سيارة معطلة، ثم ساعده شخص ثانٍ فزادت القوة المحصلة. ماذا يحدث لتسارع السيارة؟ ولماذا؟", "One person was pushing a broken-down car, then a second person helped and the net force increased. What happens to the acceleration of the car? Why?"),
                    T("يزداد تسارع السيارة، لأن القوة المحصلة زادت وكتلة السيارة لم تتغير.", "The acceleration of the car increases, because the net force increased and the mass of the car did not change."),
                    T("هل تغيرت كتلة السيارة؟", "Did the mass of the car change?"))
            ])
        { Quantities = ("F = m a", "m") },
        new("second-mass",
            T("زيادة الكتلة لا تقلل التسارع عندما تكون القوة المحصلة ثابتة.", "A larger mass does not give a smaller acceleration when the net force stays the same."),
            T("عندما تبقى القوة المحصلة ثابتة يقل التسارع كلما زادت الكتلة.", "When the net force stays the same, the acceleration decreases as the mass increases."),
            Rx(@"تسارع.{0,90}(?:عكسي.{0,20}كتل|كلما\s+زادت\s+الكتله)|(?:زادت|تزداد|ازدياد)\s+(?:ال)?كتل.{0,60}تسارع|inversely\s+proportional\s+to\s+(?:the\s+|its\s+)?mass|acceleration\s+decreases.{0,30}mass"),
            [
                new(T("تتحرك شاحنتان متماثلتان بالقوة المحصلة نفسها، إحداهما فارغة والأخرى محملة بالرمل. تكتسب الشاحنة الفارغة السرعة أسرع لأن كتلتها أقل.",
                      "The same net force acts on two identical trucks, one empty and one loaded with sand. The empty truck gains speed faster because its mass is smaller."),
                    T("تؤثر القوة المحصلة نفسها في دراجة، ثم في الدراجة بعد وضع حقيبة ثقيلة عليها. ماذا يحدث للتسارع؟ ولماذا؟", "The same net force acts on a bicycle, and then on the bicycle with a heavy bag on it. What happens to the acceleration? Why?"),
                    T("يقل التسارع، لأن الكتلة زادت والقوة المحصلة لم تتغير.", "The acceleration decreases, because the mass increased and the net force did not change."),
                    T("ما الذي غيرته الحقيبة: القوة المحصلة أم الكتلة؟", "What did the bag change: the net force or the mass?")),
                new(T("تدفع بيدك كرة طاولة ثم كرة سلة بالقوة نفسها. تنطلق كرة الطاولة أسرع بكثير لأن كتلتها أقل.", "You push a table-tennis ball and then a basketball with the same force. The table-tennis ball shoots away much faster because its mass is smaller."),
                    T("تُسحب زلاجة عليها صناديق، ثم تُنزل الصناديق وتُسحب الزلاجة بالقوة المحصلة نفسها. ماذا يحدث لتسارعها؟ ولماذا؟", "A sledge with boxes on it is pulled, then the boxes are taken off and the sledge is pulled with the same net force. What happens to its acceleration? Why?"),
                    T("يزداد تسارع الزلاجة، لأن كتلتها أصبحت أقل والقوة المحصلة لم تتغير.", "The acceleration of the sledge increases, because its mass became smaller and the net force did not change."),
                    T("هل أصبحت الكتلة أكبر أم أقل؟", "Did the mass become larger or smaller?")),
                new(T("يدفع محرك قاربًا يحمل راكبًا واحدًا فينطلق بسرعة. بالقوة المحصلة نفسها ينطلق القارب ببطء عندما يحمل ثمانية ركاب.", "An engine pushes a boat with one passenger and it starts quickly. With the same net force the boat starts slowly when it carries eight passengers."),
                    T("تدفع القوة المحصلة نفسها صندوقًا من الخشب وصندوقًا من الحديد كتلته أكبر. قارن تسارع الصندوقين مع ذكر السبب. أيهما أقل؟", "The same net force pushes a wooden box and an iron box with a larger mass. Compare the acceleration of the boxes and give the reason. Which is smaller?"),
                    T("تسارع صندوق الحديد أقل، لأن كتلته أكبر والقوة المحصلة هي نفسها.", "The acceleration of the iron box is smaller, because its mass is larger and the net force is the same."),
                    T("القوة هي نفسها. ما الذي اختلف بين الصندوقين؟", "The force is the same. What is different between the boxes?"))
            ])
        { Quantities = ("F = m a", "F") },

        // ---- Newton's first law -------------------------------------------------------------------------------------------------------
        new("first-force",
            T("الجسم المتحرك يحتاج دائمًا إلى قوة محصلة كي يستمر في حركته.", "A moving object always needs a net force to keep moving."),
            T("الجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم ما لم تؤثر فيه قوة محصلة.", "A moving object keeps moving at constant speed in a straight line unless a net force acts on it."),
            Rx(@"متحرك.{0,60}(?:ما\s+لم|الا\s+اذا).{0,20}قوه|القوه\s+المحصله\s+صفر|moving.{0,80}unless|net\s+force\s+is\s+zero"),
            [
                new(T("ينزلق قرص على سطح جليدي أملس بعد أن تتركه العصا. لا شيء يدفعه بعد ذلك، ومع هذا يستمر في الحركة.", "A puck slides over smooth ice after the stick has left it. Nothing pushes it any more, and yet it keeps moving."),
                    T("تتحرك مركبة في الفضاء بعيدًا عن كل شيء، ثم يُطفأ محركها فلا تؤثر فيها قوة محصلة. كيف تستمر حركتها؟", "A spacecraft moves far away from everything, then its engine is switched off and no net force acts on it. How does its motion continue?"),
                    T("تستمر في الحركة بسرعة ثابتة في خط مستقيم، لأنه لا توجد قوة محصلة تغير حركتها.", "It keeps moving at constant speed in a straight line, because there is no net force to change its motion."),
                    T("ما الذي يلزم لتغيير حركة الجسم؟", "What is needed to change the motion of an object?")),
                new(T("تسير سيارة على طريق مستقيم وعدادها ثابت. دفع المحرك يساوي ما يعيقها، فالقوة المحصلة صفر، والسيارة تتحرك.", "A car drives on a straight road and its speedometer does not change. The push of the engine equals what resists it, so the net force is zero, and the car moves."),
                    T("يهبط مظلي بسرعة ثابتة في خط مستقيم. ما مقدار القوة المحصلة المؤثرة فيه؟ ولماذا؟", "A parachutist comes down at constant speed in a straight line. How large is the net force? Why?"),
                    T("القوة المحصلة صفر، لأن سرعته ثابتة واتجاه حركته لا يتغير.", "The net force is zero, because the speed is constant and the direction of motion does not change."),
                    T("هل تتغير حركته؟", "Does the motion change?"))
            ])
        {
            Topic = FirstLaw,
            Asks = Rx(@"سرعه\s+ثابته|يستمر|تستمر|يحتاج|تحتاج|القوه\s+المحصله|constant\s+speed|keeps?\s+moving|continue|\bneeds?\b|net\s+force"),
            Says = Rx(@"يحتاج|تحتاج|يتوقف|تتوقف|توقف|لا\s+يتحرك|قوه|needs?\b|\bstops?\b|force")
        },
        new("first-mass",
            T("لا علاقة لكتلة الجسم بقصوره الذاتي، أو يقل القصور الذاتي بزيادة الكتلة.", "The mass of an object has nothing to do with its inertia, or inertia decreases as the mass increases."),
            T("كلما زادت كتلة الجسم زاد قصوره الذاتي.", "An object with a larger mass has more inertia."),
            Rx(@"كتل.{0,30}قصور|larger\s+mass\s+has\s+more\s+inertia|mass.{0,30}more\s+inertia"),
            [
                new(T("يصعب إيقاف قطار متحرك أكثر من إيقاف دراجة تسير بالسرعة نفسها، لأن كتلة القطار أكبر بكثير.", "A moving train is harder to stop than a bicycle at the same speed, because the mass of the train is much larger."),
                    T("أمامك حقيبة مملوءة بالحجارة وحقيبة فارغة، وكلتاهما ساكنة. أيهما قصورها الذاتي أكبر؟ ولماذا؟", "A bag full of stones and an empty bag are both at rest. Which has more inertia? Why?"),
                    T("القصور الذاتي للحقيبة المملوءة أكبر وللفارغة أقل، لأن كتلة المملوءة أكبر.", "The full bag has more inertia and the empty one less, because the mass of the full bag is larger."),
                    T("أي الحقيبتين يصعب تغيير حالتها؟", "Which bag is harder to set in motion?")),
                new(T("يحرك طفل كرة شاطئ بإصبعه، لكنه لا يكاد يحرك كرة حديدية بالحجم نفسه، لأن كتلتها أكبر.", "A child moves a beach ball with one finger, but can hardly move an iron ball of the same size, because its mass is larger."),
                    T("تتوقف شاحنة محملة وسيارة صغيرة كانتا تسيران بالسرعة نفسها. أيهما يصعب إيقافها أكثر من حيث القصور الذاتي؟ ولماذا؟", "A loaded truck and a small car travel at the same speed. Thinking of inertia, which is harder to stop? Why?"),
                    T("الشاحنة، لأن كتلتها أكبر فقصورها الذاتي أكبر.", "The truck, because its mass is larger and so it has more inertia."),
                    T("بماذا يرتبط القصور الذاتي؟", "What is inertia connected with?"))
            ])
        { Topic = FirstLaw, Asks = Rx(@"كتل|اثقل|\bmass|heavier"), Says = Rx(@"كتل|اثقل|اخف|\bmass|heav|light") },

        // ---- Weight, friction, work, power, simple machines, motion -------------------------------------------------------------------
        new("weight-mass",
            T("تتغير كتلة الجسم عندما ينتقل إلى مكان جاذبيته مختلفة.", "The mass of an object changes when it moves to a place with a different gravity."),
            T("يتغير الوزن بتغير الجاذبية، أما الكتلة فلا تتغير بتغير المكان.", "The weight changes with gravity, but the mass does not change when the place changes."),
            Rx(@"لا\s+تتغير\s+(?:ال)?كتل|كتل.{0,25}(?:لا\s+تتغير|تبقي|ثابته)|mass\s+(?:stays\s+the\s+same|does\s+not\s+change)"),
            [
                new(T("كيس من الأرز يؤخذ إلى القمر. كمية الأرز فيه لا تنقص، لكن رفعه يصبح أسهل لأن وزنه أصبح أقل.", "A bag of rice is taken to the Moon. The amount of rice in it does not become smaller, but it is easier to lift because its weight is smaller."),
                    T("ينقل رائد فضاء صندوق أدوات من الأرض إلى القمر. ماذا يحدث لكتلة الصندوق؟ وماذا يحدث لوزنه؟", "An astronaut takes a toolbox from the Earth to the Moon. What happens to the mass of the box? What happens to its weight?"),
                    T("تبقى كتلة الصندوق كما هي، ويقل وزنه لأن جاذبية القمر أضعف.", "The mass of the box stays the same, and its weight becomes smaller because the gravity of the Moon is weaker."),
                    T("أي الكميتين تعتمد على جذب المكان للجسم؟", "Which of the two depends on how strongly the place attracts the object?")),
                new(T("كرة معدنية كتلتها على الأرض هي كتلتها نفسها على القمر، لأن مادتها لم تتغير. الميزان النابضي يقرأ قيمة أقل لأنه يقيس الوزن.", "A metal ball has the same mass on the Earth and on the Moon, because its matter did not change. A spring balance reads a smaller value because it measures the weight."),
                    T("يقول زميلك إن كتابًا يفقد جزءًا من كتلته على القمر. ما الذي يتغير فعلًا وما الذي لا يتغير؟", "A classmate says that a book loses part of its mass on the Moon. What really changes and what does not?"),
                    T("الذي يتغير هو وزن الكتاب، أما كتلته فلا تتغير.", "The weight of the book changes, but its mass does not change."),
                    T("هل تغيرت كمية المادة في الكتاب؟", "Did the amount of matter in the book change?"))
            ])
        { Topic = Rx(@"وزن|\bweight"), Asks = Rx(@"قمر|كوكب|تتغير|يتغير|moon|planet|chang"), Says = Rx(@"كتل|وزن|\bmass|weight") },
        new("friction-surface",
            T("لا علاقة لخشونة السطحين بقوة الاحتكاك، أو يقل الاحتكاك على السطح الخشن.", "The roughness of the surfaces has nothing to do with friction, or friction is smaller on a rough surface."),
            T("تزداد قوة الاحتكاك كلما كان السطحان أكثر خشونة، وتقل عند استخدام الزيت بينهما.", "Friction increases when the surfaces are rougher, and decreases when oil is used between them."),
            Rx(@"احتكاك.{0,40}(?:خشون|خشن)|friction\s+increases.{0,40}rough"),
            [
                new(T("تتوقف كرة تتدحرج على عشب ملعب بسرعة، لكنها تصل بعيدًا على أرض قاعة ملساء لأن الاحتكاك هناك أقل.", "A ball that rolls on the grass of a pitch stops soon, but it gets far on the smooth floor of a hall because the friction there is smaller."),
                    T("تدفع صندوقًا على بلاط أملس ثم على إسفلت خشن. على أي سطح تكون قوة الاحتكاك أكبر؟ ولماذا؟", "You push a box over smooth tiles and then over rough asphalt. On which surface is friction larger? Why?"),
                    T("قوة الاحتكاك أكبر على الإسفلت وأقل على البلاط، لأن الإسفلت أكثر خشونة.", "Friction is larger on the asphalt and smaller on the tiles, because the asphalt is rougher."),
                    T("أي السطحين يعيق الانزلاق أكثر؟", "Which surface resists sliding more?")),
                new(T("يصعب فتح باب مفصلاته جافة، ثم يفتح بسهولة بعد وضع قطرات من الزيت عليها.", "A door with dry hinges is hard to open, and it opens easily after a few drops of oil are put on them."),
                    T("يضع عامل زيتًا بين قطعتين معدنيتين تنزلقان إحداهما على الأخرى. ماذا يحدث لقوة الاحتكاك بينهما؟", "A worker puts oil between two metal parts that slide over each other. What happens to the friction between them?"),
                    T("تقل قوة الاحتكاك بين القطعتين عند استخدام الزيت.", "The friction between the two parts decreases when oil is used."),
                    T("هل يصبح الانزلاق أسهل أم أصعب؟", "Does sliding become easier or harder?"))
            ])
        { Topic = Rx(@"احتكاك|friction"), Asks = Rx(@"خشون|خشن|زيت|املس|ملسا|سطح|rough|smooth|\boil|surface"), Says = Rx(@"احتكاك|خشن|خشون|زيت|املس|friction|rough|smooth|\boil") },
        new("work-motion",
            T("كل جهد متعب هو شغل، حتى إذا لم يتحرك الجسم.", "Every tiring effort is work, even when the object does not move."),
            T("إذا لم يتحرك الجسم فإن الشغل المبذول عليه يساوي صفرًا، مهما كانت القوة كبيرة.", "If the object does not move, the work done on it is zero, however large the force is."),
            Rx(@"(?:لم|لا)\s+يتحرك.{0,60}(?:صفر|شغل)|شغل.{0,40}مسافه|not\s+move.{0,60}(?:zero|work)|work.{0,40}distance"),
            [
                new(T("يحمل لاعب أثقالًا فوق رأسه دون أن تتحرك. ذراعاه تتعبان، لكن الأثقال لا تقطع مسافة، فلا يبذل عليها شغلًا في هذه اللحظات.", "A weightlifter holds the weights still above the head. The arms get tired, but the weights cover no distance, so no work is done on them during that time."),
                    T("يدفع سائق شاحنة عالقة بكل قوته فلا تتحرك. ما مقدار الشغل المبذول على الشاحنة؟ ولماذا؟", "A driver pushes a stuck truck with full strength and it does not move. How much work is done on the truck? Why?"),
                    T("الشغل صفر، لأن الشاحنة لم تتحرك أي مسافة.", "The work is zero, because the truck did not move any distance."),
                    T("ما المسافة التي قطعتها الشاحنة؟", "What distance did the truck cover?")),
                new(T("تسحب طالبة درجًا عالقًا في المكتب فلا يتحرك: لا شغل. عندما ينفتح الدرج وتسحبه تبدأ يدها ببذل شغل عليه.", "A student pulls a stuck drawer and it does not move: no work. When the drawer opens and she pulls it out, her hand begins to do work on it."),
                    T("يدفع طالب عربة فتتحرك، ويدفع طالب آخر عمودًا ثابتًا بالقوة نفسها. من منهما يبذل شغلًا؟ ولماذا؟", "One student pushes a trolley and it moves; another pushes a fixed pole with the same force. Which of them does work? Why?"),
                    T("الذي يدفع العربة يبذل شغلًا، لأن العربة تتحرك، أما العمود فلا يتحرك فالشغل عليه صفر.", "The one who pushes the trolley does work, because the trolley moves; the pole does not move, so the work on it is zero."),
                    T("أي الجسمين يقطع مسافة؟", "Which object covers a distance?"))
            ])
        { Topic = Rx(@"شغل|\bwork\b"), Asks = Rx(@"(?:لم|لا)\s+(?:يتحرك|تتحرك)|جدار|يتعب|صفر|not\s+move|\bwall|tired|\bzero"), Says = Rx(@"يتعب|تعب|جهد|كبير|tired|effort|hard|large|big") },
        new("power-time",
            T("القدرة تعني الشغل نفسه، ولا علاقة لها بالزمن.", "Power is the same as work and has nothing to do with time."),
            T("الآلة الأكبر قدرة تنجز الشغل نفسه في زمن أقل.", "A machine with more power does the same work in less time."),
            Rx(@"الشغل\s+نفسه.{0,20}زمن\s+اقل|شغل.{0,30}(?:خلال|علي|وحده).{0,12}(?:ال)?زمن|same\s+work\s+in\s+less\s+time|work\s+done\s+in\s+each\s+unit\s+of\s+time|p\s*=\s*w\s*/\s*t"),
            [
                new(T("مضختان تملآن خزانين متماثلين. الأولى تنتهي في زمن أقل. الشغل نفسه، لكن قدرة المضخة الأولى أكبر.", "Two pumps fill two identical tanks. The first finishes in less time. The work is the same, but the first pump has more power."),
                    T("ترفع رافعتان حملين متماثلين إلى الارتفاع نفسه، والأولى تنتهي قبل الثانية. أي الرافعتين قدرتها أكبر؟ ولماذا؟", "Two cranes lift identical loads to the same height, and the first finishes before the second. Which crane has more power? Why?"),
                    T("قدرة الرافعة الأولى أكبر، لأنها أنجزت الشغل نفسه في زمن أقل.", "The first crane has more power, because it did the same work in less time."),
                    T("هل اختلف الشغل أم الزمن؟", "Is the work different, or the time?")),
                new(T("يحمل عاملان عددًا متساويًا من الصناديق المتماثلة إلى الطابق الأول. العامل الذي ينتهي مبكرًا قدرته أكبر، مع أن الشغل متساوٍ.", "Two workers carry the same number of identical boxes to the first floor. The worker who finishes early has more power, although the work is equal."),
                    T("يصعد مصعدان الحمولة نفسها إلى الطابق نفسه، أحدهما أبطأ. قارن الشغل والقدرة في الحالتين. أي المصعدين قدرته أقل؟", "Two lifts raise the same load to the same floor, and one is slower. Compare the work and the power. Which lift has less power?"),
                    T("الشغل متساوٍ، وقدرة المصعد الأبطأ أقل لأنه يحتاج إلى زمن أكبر.", "The work is equal, and the slower lift has less power because it needs more time."),
                    T("على ماذا تعتمد القدرة غير الشغل؟", "What does power depend on besides work?"))
            ])
        { Quantities = ("P = W / t", "W") },
        new("machine-work",
            T("الآلة البسيطة توفر الشغل أو تنتج طاقة.", "A simple machine saves work or creates energy."),
            T("لا توفر الآلة البسيطة الشغل. ما توفره من قوة يقابله زيادة في المسافة.", "A simple machine does not save work. The force that it saves is matched by a longer distance."),
            Rx(@"لا\s+توفر.{0,25}شغل|قوه.{0,40}زياده\s+في\s+المسافه|يزيد\s+المسافه|not\s+save\s+work|longer\s+distance|increases\s+the\s+distance"),
            [
                new(T("يصعد طريق جبلي بمنعطفات طويلة. تحتاج السيارة إلى قوة أقل من صعود مستقيم حاد، لكنها تقطع مسافة أطول.", "A mountain road climbs in long bends. The car needs a smaller force than on a steep straight climb, but it covers a longer distance."),
                    T("يستخدم عامل لوحًا مائلًا لرفع صندوق إلى شاحنة فيدفع بقوة أقل. هل وفر الشغل؟ وما الذي زاد في المقابل؟", "A worker uses a sloping board to raise a box into a truck and pushes with a smaller force. Did this save work? What became larger instead?"),
                    T("لم يوفر الشغل، فالقوة أقل لكن المسافة أكبر.", "It did not save work: the force is smaller but the distance is larger."),
                    T("قارن طول اللوح بارتفاع الشاحنة.", "Compare the length of the board with the height of the truck.")),
                new(T("ترفع غطاء علبة دهان بمفك طويل. تتحرك يدك مسافة كبيرة بقوة صغيرة، ويتحرك الغطاء مسافة صغيرة.", "You lift the lid of a paint tin with a long screwdriver. Your hand moves a large distance with a small force, and the lid moves a small distance."),
                    T("يقول زميلك إن الرافعة تعطي شغلًا أكثر مما يبذله الشخص. ما الصحيح عن الشغل والقوة والمسافة؟", "A classmate says that a lever gives more work than the person does. What is right about the work, the force and the distance?"),
                    T("الرافعة لا توفر الشغل، بل تقلل القوة اللازمة مقابل زيادة المسافة.", "The lever does not save work; it reduces the force needed in exchange for a longer distance."),
                    T("ماذا يحدث للمسافة التي تتحركها اليد؟", "What happens to the distance that the hand moves?"))
            ])
        { Topic = Rx(@"بسيطه|رافعه|بكره|بكرات|مائل|ماىل|مايل|simple\s+machine|lever|pulley|inclined"), Asks = Rx(@"شغل|طاقه|\bwork\b|energy"), Says = Rx(@"شغل|طاقه|\bwork\b|energy") },
        new("speed-acceleration",
            T("الجسم السريع له دائمًا تسارع كبير.", "A fast object always has a large acceleration."),
            T("التسارع يصف تغير السرعة، والجسم الذي يتحرك بسرعة ثابتة في خط مستقيم تسارعه صفر.", "Acceleration describes how the velocity changes, and an object at constant speed in a straight line has zero acceleration."),
            Rx(@"تسارع.{0,25}(?:صفر|تغير|التغير)|zero\s+acceleration|acceleration\s+(?:is\s+the\s+change|describes\s+how)"),
            [
                new(T("تطير طائرة ركاب بسرعة كبيرة لا تتغير وفي خط مستقيم. سرعتها كبيرة، لكن تسارعها صفر.", "An airliner flies at a high speed that does not change, in a straight line. Its speed is high, but its acceleration is zero."),
                    T("يسير قطار سريع بسرعة ثابتة كبيرة في خط مستقيم. ما تسارعه؟ ولماذا؟", "A fast train travels at a high constant speed in a straight line. What is its acceleration? Why?"),
                    T("تسارعه صفر، لأن سرعته واتجاه حركته لا يتغيران.", "Its acceleration is zero, because its speed and direction do not change."),
                    T("هل تتغير سرعة القطار؟", "Does the speed of the train change?")),
                new(T("تنطلق دراجة من السكون ببطء. سرعتها صغيرة، لكنها تزداد، لذلك لها تسارع.", "A bicycle starts slowly from rest. Its speed is low, but it increases, so it has an acceleration."),
                    T("سيارة سريعة تسير بسرعة ثابتة في خط مستقيم، ودراجة بطيئة تزداد سرعتها. أيهما لها تسارع؟ ولماذا؟", "A fast car travels at constant speed in a straight line, and a slow bicycle speeds up. Which has an acceleration? Why?"),
                    T("الدراجة لها تسارع، لأن سرعتها تتغير، أما السيارة فتسارعها صفر.", "The bicycle has an acceleration, because its speed changes; the acceleration of the car is zero."),
                    T("أي السرعتين تتغير؟", "Which of the two speeds changes?"))
            ])
        { Topic = Rx(@"السرعه\s+والتسارع|speed\s+and\s+acceleration"), Asks = Rx(@"تسارع|accelerat"), Says = Rx(@"تسارع|سريع|accelerat|fast") }
    ];
}
