using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Providers.Hosted;
using Orbit.Web.Ai;

/// <summary>
/// Step 6: free-tier hosted providers in the real web registration. Start-up rules for the $0 budget, key-setting names and endpoints, and
/// that configured providers are registered but cannot be used without the explicit switches. No network call is made.
/// </summary>
internal static class AiCoreStep6Checks
{
    public static Task RunAsync()
    {
        Verify.Section("AI core step 6: free-tier hosted providers, zero budget and key handling (no network)");
        static HostedProviderOptions Groq(Action<HostedProviderOptions>? c = null)
        {
            var o = new HostedProviderOptions { Kind = "openai-compatible", BaseUrl = "https://api.groq.com/openai/v1", Model = "openai/gpt-oss-120b", ApiKeySetting = "ORBIT_GROQ_API_KEY" };
            c?.Invoke(o);
            return o;
        }
        ValidateOptionsResult Validate(Action<AiOptions> configure)
        {
            var options = new AiOptions();
            configure(options);
            return new AiOptionsValidator(Options.Create(new AiFeatureOptions { Enabled = true })).Validate(null, options);
        }
        Verify.That(Validate(o => o.Providers.Hosted["groq"] = Groq()).Succeeded, "a well-formed free-tier entry is accepted (registered, not selected)");
        Verify.That(Validate(o => o.Providers.Hosted["groq"] = Groq(g => g.RequireFreeModel = false)).Failed,
            "with the external budget at $0 the free-model guard cannot be switched off");
        Verify.That(Validate(o => { o.Providers.ExternalBudgetUsd = 5; o.Providers.Hosted["groq"] = Groq(g => g.RequireFreeModel = false); }).Succeeded,
            "only an explicit non-zero budget (a later, approved decision) allows paid models");
        Verify.That(Validate(o => o.Providers.Hosted["groq"] = Groq(g => g.ApiKeySetting = "gsk_live_0123456789abcdefghij")).Failed &&
                    Validate(o => o.Providers.Hosted["gemini"] = Groq(g => { g.Kind = "gemini"; g.ApiKeySetting = "AIzaSyD0123456789abcdefghijklmnopqrstu"; })).Failed,
            "a key pasted where the setting NAME belongs is refused at start-up");
        Verify.That(Validate(o => o.Providers.Hosted["groq"] = Groq(g => g.BaseUrl = "http://api.groq.com/openai/v1")).Failed &&
                    Validate(o => o.Providers.Hosted["groq"] = Groq(g => g.BaseUrl = "https://user:pass@api.groq.com/openai/v1")).Failed,
            "a hosted endpoint must be https without credentials");
        Verify.That(Validate(o => o.Providers.Hosted["groq"] = Groq(g => g.Headers["Authorization"] = "Bearer x")).Failed,
            "extra headers can never carry credentials");
        Verify.That(Validate(o => o.Providers.Hosted["groq"] = Groq(g => g.Kind = "anthropic")).Failed, "an unknown adapter kind is refused");

        // The real web registration: configured entries exist as keyed providers, but selecting one still needs HostedAllowed.
        var settings = new Dictionary<string, string?>
        {
            ["Orbit:Ai:Providers:Hosted:groq:Kind"] = "openai-compatible", ["Orbit:Ai:Providers:Hosted:groq:BaseUrl"] = "https://api.groq.com/openai/v1",
            ["Orbit:Ai:Providers:Hosted:groq:Model"] = "openai/gpt-oss-120b", ["Orbit:Ai:Providers:Hosted:groq:ApiKeySetting"] = "ORBIT_GROQ_API_KEY",
        };
        using (var registered = TestWorld.BuildServices(true, settings))
            Verify.That(registered.GetRequiredKeyedService<IChatModelProvider>("groq") is OpenAiCompatibleChatProvider { IsLocal: false } &&
                        registered.GetRequiredService<IChatModelProvider>().IsLocal,
                "the free-tier entry is registered under its name while the active provider stays the local default");
        settings["Orbit:Ai:Providers:Chat"] = "groq";
        var blocked = false;
        try { using var selected = TestWorld.BuildServices(true, settings); selected.GetRequiredService<IChatModelProvider>(); }
        catch (Exception ex) when (ex is OptionsValidationException or InvalidOperationException or AggregateException) { blocked = true; }
        Verify.That(blocked, "selecting the hosted entry without HostedAllowed stops the application");
        return Task.CompletedTask;
    }
}
