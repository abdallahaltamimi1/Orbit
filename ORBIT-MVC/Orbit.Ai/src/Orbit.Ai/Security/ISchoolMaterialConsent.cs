namespace Orbit.Ai.Security;

/// <summary>
/// Whether a school allows its own learning material to be processed by an external AI provider. The host answers from its records, for every request
/// again: the engine never keeps an answer. Without this service the material always stays inside ORBIT.
/// </summary>
public interface ISchoolMaterialConsent
{
    /// <summary>True only when every one of these sources is learning material of this school AND the school has opted in at this moment.</summary>
    Task<bool> MayLeaveAsync(string schoolId, IReadOnlyCollection<string> sourceIds, CancellationToken ct);
}
