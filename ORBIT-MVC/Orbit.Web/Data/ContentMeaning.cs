namespace Orbit.Web.Data;

/// <summary>One published item whose meaning can be compared. Text is what the item says about itself: its unit, title and description.</summary>
public sealed record MeaningItem(string Kind, Guid Id, string Text);

/// <summary>
/// Compares texts by meaning. The implementation (Ai/Classroom/LocalContentMeaning.cs) uses the embedding model on ORBIT's own computer and nothing else.
/// Every method returns null when that model is not available, and the caller then shows nothing.
/// </summary>
public interface IContentMeaning
{
    Task<IReadOnlyList<double>?> CompareAsync(IReadOnlyList<(string First, string Second)> pairs, CancellationToken ct);
    /// <summary>How near each item is to a text, from 0 to 1. The meaning of an item is stored and worked out again only when its text changes.</summary>
    Task<IReadOnlyDictionary<Guid, double>?> NearAsync(string text, IReadOnlyList<MeaningItem> items, CancellationToken ct);
}
