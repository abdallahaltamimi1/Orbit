using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Step 1: Arabic lesson timings. The minute words were matched against NORMALIZED text in their unnormalized spelling (دقيقة -> دقيقه,
/// دقائق -> دقايق), so «15 دقيقة» was refused as an invented number (Groq run 20261219-172629, Create Newton ar). A duration is a lesson
/// timing only in a clause without a measured quantity or a motion/rate; elsewhere it is a value and must be printed in the sources.
/// </summary>
public class LessonTimingTests
{
    private const string Book = "مثال: عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 3 m/s². نشاط: يسحب الطلبة عربة على سطح أفقي بقوة ثابتة.";
    private static readonly RetrievedChunk[] Sources =
        [new(new Chunk { Id = "b", SourceId = "book", Version = 1, Ordinal = -1, PageStart = 1, PageEnd = 1, Text = Book },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0)];

    private static string? Check(string sentence) => LessonClaimSupport.CheckSymbols(sentence, "قوانين نيوتن", Sources);

    [Theory]
    // The recorded sentence.
    [InlineData("- توزيع الوقت: 10 دقائق شرح التجربة، 15 دقيقة تنفيذ التجربة وتسجيل البيانات، 5 دقائق مناقشة النتائج [S1].")]
    [InlineData("- ١٥ دقيقة: تنفيذ النشاط في مجموعات.")]                    // Arabic-Indic digits
    [InlineData("- 15\u202Fدقيقة: تنفيذ النشاط في مجموعات.")]               // narrow no-break space
    [InlineData("- 15\u00A0دقيقة لتنفيذ النشاط.")]                           // no-break space
    [InlineData("- (15 دقيقةً) عمل جماعي.")]                                 // diacritic
    [InlineData("- 10-15 دقيقة للنقاش.")]                                    // range
    [InlineData("- خلال 20 دقيقتين ... ثم 25 د للتقويم.")]
    [InlineData("- 15 minutes: small groups repeat the activity.")]
    [InlineData("- Spend 20 mins on group discussion.")]
    [InlineData("- 15 min: Small groups pull the 2 kg trolley with 6 N [S1].")]   // the colon ends the timing clause; 2 kg and 6 N are printed
    public void Lesson_timings_are_logistics(string sentence) => Assert.Null(Check(sentence));

    [Theory]
    [InlineData("- تتحرك العربة لمدة 15 دقيقة.")]                            // motion: a value
    [InlineData("- يقطع العداء المسافة خلال 25 دقيقة.")]
    [InlineData("- The trolley moves for 15 minutes.")]
    [InlineData("- The speed is measured over 12 minutes.")]
    [InlineData("- تسحب العربة 2 kg خلال 15 دقيقة.")]                       // a measured quantity in the same clause
    [InlineData("- 200 دقيقة للنشاط.")]                                       // longer than any lesson
    [InlineData("- 12.5 دقيقة للنشاط.")]                                      // not a whole number of minutes
    [InlineData("- سجل 25 قراءة.")]                                           // not a duration at all
    public void Durations_in_a_scientific_context_or_odd_values_are_still_checked(string sentence) => Assert.Equal("invented number", Check(sentence));

    [Fact] public void An_unprinted_quantity_next_to_a_timing_is_still_refused() =>
        Assert.Equal("unsupported quantity", Check("- 15 دقيقة: تسحب العربة بقوة 9 N."));

    [Fact] public void Numbers_printed_in_the_sources_and_section_ordinals_still_pass()
    {
        Assert.Null(Check("10) ExplanationTeacher: - شرح مثال العربة 2 kg و 6 N [S1]."));
        Assert.Equal("invented number", Check("- سجل الطلبة 47 محاولة."));
    }
}
