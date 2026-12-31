using System.Collections.Concurrent;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>A report with what is needed to change it, to run it again and to make the files.</summary>
public sealed record SmartStored(SmartReport Report, SmartSpec Spec, Guid UserId, Guid SchoolId, string Fingerprint);

/// <summary>
/// The recent reports of each person in the memory of the server: at most <see cref="PerPerson"/> each, for <see cref="Keep"/>. A restart empties it, and the page
/// says so. It is used only while the table of <see cref="SmartReportHistory"/> cannot be used. Every read needs the owner's user id, so a report id alone opens
/// nothing. It also makes sure that a person makes one report at a time.
/// </summary>
public sealed class SmartReportStore(TimeProvider clock)
{
    public const int PerPerson = 20;
    public static readonly TimeSpan Keep = TimeSpan.FromHours(4);
    /// <summary>An identical request within this time shows the same report again, without new queries and without another AI call.</summary>
    private static readonly TimeSpan Same = TimeSpan.FromMinutes(5);
    private const int MaxPeople = 500;

    private readonly ConcurrentDictionary<Guid, List<SmartStored>> people = new();
    private readonly ConcurrentDictionary<Guid, bool> working = new();

    /// <summary>One report at a time for each person: a double click must not start two.</summary>
    public bool TryStart(Guid user) => working.TryAdd(user, true);
    public void Finish(Guid user) => working.TryRemove(user, out _);

    public void Add(SmartStored item)
    {
        var list = people.GetOrAdd(item.UserId, _ => []);
        lock (list)
        {
            Clean(list);
            list.Insert(0, item);
            if (list.Count > PerPerson) list.RemoveRange(PerPerson, list.Count - PerPerson);
        }
        if (people.Count <= MaxPeople) return;
        foreach (var (user, other) in people)
        {
            bool empty;
            lock (other) { Clean(other); empty = other.Count == 0; }
            if (empty) people.TryRemove(user, out _);
        }
    }

    public IReadOnlyList<SmartStored> List(Guid user)
    {
        if (!people.TryGetValue(user, out var list)) return [];
        lock (list) { Clean(list); return list.ToList(); }
    }

    public SmartStored? Find(Guid user, Guid id) => List(user).FirstOrDefault(r => r.Report.Id == id);
    public SmartStored? FindSame(Guid user, string fingerprint) => List(user).FirstOrDefault(r => r.Fingerprint == fingerprint && clock.GetUtcNow() - r.Report.GeneratedAt < Same);

    public bool Remove(Guid user, Guid id)
    {
        if (!people.TryGetValue(user, out var list)) return false;
        lock (list) return list.RemoveAll(r => r.Report.Id == id) > 0;
    }

    private void Clean(List<SmartStored> list) => list.RemoveAll(r => clock.GetUtcNow() - r.Report.GeneratedAt > Keep);
}
