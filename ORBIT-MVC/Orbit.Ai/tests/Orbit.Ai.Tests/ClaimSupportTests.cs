using Orbit.Ai.Rag;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Tests;

public class ClaimSupportTests
{
    [Fact]
    public void Accepts_a_claim_with_its_number_in_the_cited_span()
    {
        Assert.True(ClaimSupport.HasSupportedClaims(
            "The acceleration is 9.8 m/s² [S1].", "What is the acceleration?",
            ["The acceleration is 9.8 m/s²."], "en"));
    }

    [Fact]
    public void Rejects_a_decorative_citation_for_an_absent_constant()
    {
        Assert.False(ClaimSupport.HasSupportedClaims(
            "The gravitational constant is 6.674e-11 [S1].", "What is the gravitational constant?",
            ["Gravitational force is one of the forces acting on an object."], "en"));
    }

    [Fact]
    public void Rejects_an_equation_absent_from_the_cited_span()
    {
        Assert.False(ClaimSupport.HasSupportedClaims(
            "Hooke's law states F = kx [S1].", "State Hooke's law.",
            ["The force and extension are proportional within the elastic limit."], "en"));
    }

    [Fact]
    public void Accepts_an_equation_present_in_the_cited_span()
    {
        Assert.True(ClaimSupport.HasSupportedClaims("The source gives F = ma [S1].", "What is Newton's formula?",
            ["Newton's second law gives F = ma for net force."], "en"));
    }

    [Fact]
    public void Equivalent_denominator_parentheses_preserve_source_equation_check()
    {
        const string source = "a = (0 - 45)/(3) = -15 m/s². The car slows down.";
        Assert.True(ClaimSupport.HasSupportedClaims("a = (0 - 45) / 3 = -15 m/s² [S1].",
            "Acceleration from 45 m/s to 0 in 3 s?", [source], "en"));
        Assert.False(ClaimSupport.HasSupportedClaims("a = (0 + 45) / 3 = 15 m/s² [S1].",
            "Acceleration from 45 m/s to 0 in 3 s?", [source], "en"));
    }


    [Fact]
    public void A_number_in_another_page_region_does_not_support_a_mass_claim()
    {
        var page = new ExtractedPage(1, "")
        {
            Regions =
            [
                new ExtractedRegion(0, 0, 0, 100, 100,
                    "The object's mass is measured using a balance in kilograms and recorded carefully."),
                new ExtractedRegion(1, 100, 0, 200, 100,
                    "The acceleration was measured as 9.8 metres per second squared in the laboratory.")
            ]
        };
        var chunk = Assert.Single(new Chunker(new RagOptions()).Chunk("book", 1, [page]));
        var retrieved = new RetrievedChunk(chunk, new KnowledgeSource { Id = "book", Language = "en" }, 1, 1, 0);
        Assert.False(ClaimSupport.HasSupportedClaims("The object's mass is 9.8 kilograms [S1].",
            "What is the object's mass?", [retrieved]));
    }

    [Fact]
    public void Legacy_pdf_metadata_without_text_offsets_cannot_claim_exact_support()
    {
        var chunk = new Chunk { Text = "The mass is measured in kilograms.",
            RegionMetadata = "[{\"Page\":1,\"Number\":0}]" };
        var retrieved = new RetrievedChunk(chunk, new KnowledgeSource { Id = "book", Language = "en" }, 1, 1, 0);
        Assert.False(ClaimSupport.HasSupportedClaims("The mass is measured in kilograms [S1].",
            "What is the mass unit?", [retrieved]));
    }

    [Fact]
    public void Multiple_choice_distractors_are_not_factual_evidence()
    {
        var text = "Which body has greater collision force? A. The heavier body has greater force. " +
            "B. The lighter body has greater force. C. Both forces have equal magnitude. " +
            "D. It depends on speed.";
        var source = new RetrievedChunk(new Chunk { Text = text },
            new KnowledgeSource { Id = "book", Language = "en" }, 1, 1, 0);
        Assert.False(ClaimSupport.HasSupportedClaims("The heavier body has greater force [S1].",
            "What does the source say?", [source]));
        Assert.False(ClaimSupport.HasSupportedClaims("Both forces have equal magnitude [S1].",
            "What does the source say?", [source]));
    }

    [Fact]
    public void Rejects_uncited_and_unrelated_claims()
    {
        Assert.False(ClaimSupport.HasSupportedClaims("The mass is measured in kilograms.", "Unit of mass?",
            ["The mass is measured in kilograms."], "en"));
        Assert.False(ClaimSupport.HasSupportedClaims("Photosynthesis happens in chloroplasts [S1].", "What is photosynthesis?",
            ["The acceleration and velocity of an object change with time."], "en"));
        Assert.False(ClaimSupport.HasSupportedClaims("The acceleration is 9.8 m/s² [S1].\nThe mass is 5 kg.",
            "What is the acceleration?", ["The acceleration is 9.8 m/s²."], "en"));
    }
}
