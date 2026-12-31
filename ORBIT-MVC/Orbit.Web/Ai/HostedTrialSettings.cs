using System.Text.Json;
using Orbit.Web.Commercial.Payments.PayPal;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>
/// The NVIDIA model inside the normal application, in Development only. appsettings.Development.json says which tasks go to it and which roles may use it, so
/// no account is approved by hand. This class adds what is kept outside Git: the encrypted key, and the owner's file for the written answers of the
/// report assistant. Textbooks follow from their approval in the knowledge base (HostedTextbooks), not from here. Without a key or such an approval the
/// requests fail with a clear reason. They never change to the local model.
/// </summary>
public static class HostedTrialSettings
{
    private const string Section = "Orbit:Ai:HostedTrial", Providers = "Orbit:Ai:Providers", Reports = "Orbit:Reports:Analysis";

    /// <summary>The approvals of the owner. A missing entry means "not approved". The listed accounts only matter for the written answers of the report assistant.</summary>
    /// <param name="SyntheticDatabase">The database whose data the owner declared invented as a whole. AI Reports then need no approval per account. It counts only for the development database.</param>
    private sealed record Approvals(List<string>? TestUserIds, bool SyntheticReports = false, string? SyntheticDatabase = null);

    public static void AddHostedTrialIfConfigured(this WebApplicationBuilder builder) =>
        Console.WriteLine(Apply(builder.Configuration, builder.Environment, PayPalCredentialFile.ReadSecret));

    /// <summary>Adds the approvals to the configuration and returns one line about it for the start-up window. The line never holds an id or a key.</summary>
    public static string Apply(IConfigurationManager configuration, IHostEnvironment environment, Func<string, string?> readKey)
    {
        if (!environment.IsDevelopment())
        {
            // Written last, so it also wins over a setting that somebody copied to a real server.
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { [$"{Reports}:AllReportAccounts"] = "false" });
            return "NVIDIA: off outside Development.";
        }
        if (configuration[$"{Section}:KeyFile"] is not { Length: > 0 } keyFile) return "NVIDIA: no key file is configured, so only a key from the environment is used.";
        if (readKey(keyFile) is not { Length: > 0 } key)
            return "NVIDIA: no usable key, so teacher lessons and the tutor cannot generate. Run Set-NvidiaKey.ps1 with this Windows account.";
        Approvals? approvals = null;
        var unreadable = "";
        try
        {
            if (configuration[$"{Section}:ApprovalsFile"] is { Length: > 0 } file && File.Exists(file)) approvals = JsonSerializer.Deserialize<Approvals>(File.ReadAllText(file), JsonSerializerOptions.Web);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { unreadable = " The approvals file cannot be read."; }
        var accounts = (approvals?.TestUserIds ?? []).Where(id => Guid.TryParse(id, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var settings = new Dictionary<string, string?>();
        for (var i = 0; i < accounts.Count; i++) settings[$"{Providers}:HostedTestUserIds:{i}"] = accounts[i];
        foreach (var name in configuration.GetSection($"{Providers}:Hosted").GetChildren().Select(entry => entry["ApiKeySetting"]).OfType<string>().Distinct()) settings[name] = key;
        // The report assistant writes with the model only when the owner said that the figures of the approved accounts are invented.
        if (approvals is { SyntheticReports: true } && accounts.Count > 0)
            settings["Orbit:Reports:Analysis:Enabled"] = settings["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true";
        // The owner's statement names one database. Started with any other one, ORBIT ignores it.
        var whole = approvals?.SyntheticDatabase == OrbitAuthentication.DevelopmentDatabaseName && configuration["Orbit:DevelopmentDatabase"] == OrbitAuthentication.DevelopmentDatabaseName;
        settings[$"{Reports}:AllReportAccounts"] = whole ? "true" : "false";
        if (whole) settings[$"{Reports}:Enabled"] = settings[$"{Reports}:SyntheticDataOnly"] = "true";
        configuration.AddInMemoryCollection(settings);
        return $"NVIDIA: on for teacher lessons and the student tutor, with the textbooks whose approval in the knowledge base covers it (/admin/ai/sources). Written report answers {(settings.ContainsKey("Orbit:Reports:Analysis:Enabled") ? "on" : "off")}{(whole ? ", AI Reports for every teacher, school manager and admin" : "")}." + unreadable;
    }
}
