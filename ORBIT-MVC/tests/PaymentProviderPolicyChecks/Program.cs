using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Orbit.Web.Commercial;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.PayPal;
using Orbit.Web.Commercial.Payments.Simulation;
using Orbit.Web.Data;

// Focused regression checks for the production checkout defect: the simulated payment provider (which approves
// every payment) must never be reachable outside Development / the isolated AreaMigrationTest environment, and
// with no real provider configured, checkout must refuse before anything is charged, written or activated.
// No database is used: the checkout check points at an address that does not exist and counts connection
// attempts, so it proves the refusal happens before any database work at all.

var passed = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + description);
    passed++;
    Console.WriteLine("PASS  " + description);
}

bool Throws(Action action)
{
    try { action(); return false; }
    catch (InvalidOperationException) { return true; }
}

IConfiguration Config(string? provider)
{
    var values = new Dictionary<string, string?>();
    if (provider is not null) values["Orbit:Commercial:PaymentProvider"] = provider;
    return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}

ServiceProvider Compose(string environment, string? provider, ConnectionCounter? counter = null)
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddDbContext<OrbitIdentityContext>(options =>
    {
        // Nothing listens on port 1: any real database call would fail with a SqlException, not the
        // InvalidOperationException the fail-closed guard throws.
        options.UseSqlServer("Server=tcp:127.0.0.1,1;Database=NoDatabaseOnPurpose;Connect Timeout=1;Encrypt=False");
        if (counter is not null) options.AddInterceptors(counter);
    });
    services.AddOrbitCommercialSystem(Config(provider), new TestEnvironment(environment));
    return services.BuildServiceProvider();
}

IPaymentProvider ResolveProvider(string environment, string? provider)
{
    using var root = Compose(environment, provider);
    using var scope = root.CreateScope();
    return scope.ServiceProvider.GetRequiredService<IPaymentProvider>();
}

// 1. Selection rules (pure function).
Check(PaymentProviderSelection.Resolve(null, new TestEnvironment("Production")) == "Unavailable",
    "Production with no provider configured switches online payment off");
Check(PaymentProviderSelection.Resolve("", new TestEnvironment("Production")) == "Unavailable",
    "Production with an empty provider value switches online payment off");
Check(PaymentProviderSelection.Resolve(null, new TestEnvironment("Staging")) == "Unavailable",
    "Staging with no provider configured switches online payment off");
Check(Throws(() => PaymentProviderSelection.Resolve("Simulated", new TestEnvironment("Production"))),
    "explicitly configuring Simulated in Production is refused");
Check(Throws(() => PaymentProviderSelection.Resolve("Simulated", new TestEnvironment("Staging"))),
    "explicitly configuring Simulated in Staging is refused");
Check(Throws(() => PaymentProviderSelection.Resolve("Stripe", new TestEnvironment("Production"))),
    "an unknown provider name is refused instead of falling back");
Check(Throws(() => PaymentProviderSelection.Resolve("simulated", new TestEnvironment("Development"))),
    "a mistyped provider name is refused even in Development");
Check(PaymentProviderSelection.Resolve("Unavailable", new TestEnvironment("Development")) == "Unavailable",
    "Unavailable can be chosen explicitly in any environment");
Check(PaymentProviderSelection.Resolve(null, new TestEnvironment("Development")) == "Unavailable",
    "Development with nothing configured has no online payment, never a simulated one");
Check(PaymentProviderSelection.Resolve(null, new TestEnvironment("AreaMigrationTest")) == "Simulated",
    "the isolated AreaMigrationTest environment keeps the simulated provider by default");
Check(PaymentProviderSelection.Resolve("Simulated", new TestEnvironment("Development")) == "Simulated",
    "Simulated can still be configured explicitly in Development");
Check(PaymentProviderSelection.Resolve("JopaccSandbox", new TestEnvironment("AreaMigrationTest")) == "JopaccSandbox",
    "JoPACC Sandbox selection is preserved for its isolated environment");

// 2. Dependency-injection composition: what the running application would actually receive.
Check(ResolveProvider("Production", null) is UnavailablePaymentProvider,
    "Production registers UnavailablePaymentProvider, never SimulatedPaymentProvider");
Check(ResolveProvider("Staging", null) is UnavailablePaymentProvider,
    "Staging registers UnavailablePaymentProvider");
Check(ResolveProvider("Production", "Unavailable") is UnavailablePaymentProvider,
    "Production with an explicit Unavailable value registers UnavailablePaymentProvider");
Check(Throws(() => Compose("Production", "Simulated")),
    "the application refuses to start in Production when Simulated is configured");
Check(Throws(() => Compose("Production", "JopaccSandbox")),
    "the existing JoPACC Sandbox guard still refuses Production");
Check(ResolveProvider("Development", null) is UnavailablePaymentProvider,
    "Development without a setting registers UnavailablePaymentProvider");
Check(ResolveProvider("Development", "Simulated") is SimulatedPaymentProvider,
    "Development registers the simulated provider only when it is asked for");
Check(ResolveProvider("AreaMigrationTest", null) is SimulatedPaymentProvider,
    "AreaMigrationTest still registers the simulated provider");

// 3. Checkout boundary in Production: refused before any database work, nothing charged or activated.
{
    var counter = new ConnectionCounter();
    using var root = Compose("Production", null, counter);
    using var scope = root.CreateScope();
    var checkout = scope.ServiceProvider.GetRequiredService<CommercialCheckoutService>();
    Check(!checkout.IsOnlinePaymentAvailable, "Production checkout reports online payment as unavailable");

    string? message = null;
    try { await checkout.PayAsync(Guid.NewGuid(), null, DateTimeOffset.UtcNow, default); }
    catch (InvalidOperationException ex) { message = ex.Message; }
    Check(message == CommercialCheckoutService.OnlinePaymentUnavailableMessage,
        "PayAsync in Production is refused with the payment-unavailable reason");

    message = null;
    try { await checkout.PayAsync(Guid.NewGuid(), "succeed", DateTimeOffset.UtcNow, default); }
    catch (InvalidOperationException ex) { message = ex.Message; }
    Check(message == CommercialCheckoutService.OnlinePaymentUnavailableMessage,
        "a forged test scenario cannot bypass the Production refusal");

    Check(counter.Openings == 0,
        "the refusal happens before any database connection, so no order, payment, invoice or plan is written");
}

// 4. The unavailable provider itself can never record a payment.
{
    var unavailable = new UnavailablePaymentProvider();
    var chargeRefused = false;
    try { await unavailable.ChargeAsync(Guid.NewGuid(), 2000, "USD", default); }
    catch (InvalidOperationException) { chargeRefused = true; }
    Check(chargeRefused, "UnavailablePaymentProvider.ChargeAsync never returns a payment result");
    var refund = await unavailable.RefundAsync(Guid.NewGuid(), "ref", 2000, "USD", default);
    Check(!refund.Succeeded, "UnavailablePaymentProvider never reports a refund as executed");
}

// 5. The simulated provider, chosen on purpose in Development, still succeeds and can still be steered.
{
    using var root = Compose("Development", "Simulated");
    using var scope = root.CreateScope();
    var checkout = scope.ServiceProvider.GetRequiredService<CommercialCheckoutService>();
    Check(checkout.IsOnlinePaymentAvailable, "Development checkout still reports online payment as available");
    var simulated = (SimulatedPaymentProvider)scope.ServiceProvider.GetRequiredService<IPaymentProvider>();
    var orderId = Guid.NewGuid();
    Check((await simulated.ChargeAsync(orderId, 2000, "USD", default)).Outcome == PaymentOutcome.Succeeded,
        "the simulated provider still approves by default in Development");
    simulated.ForceNextOutcome(orderId, "fail");
    Check((await simulated.ChargeAsync(orderId, 2000, "USD", default)).Outcome == PaymentOutcome.Failed,
        "the simulated failure scenario still works in Development");
}

// 6. PayPal Sandbox: configuration and environment rules.
{
    Dictionary<string, string?> PayPal(string id = "client", string secret = "secret", string site = "https://localhost:5153", string? test = null) => new()
    {
        ["Orbit:Commercial:PaymentProvider"] = "PayPalSandbox", ["Orbit:Commercial:PayPal:ClientId"] = id,
        ["Orbit:Commercial:PayPal:Secret"] = secret, ["Orbit:Commercial:PayPal:PublicBaseUrl"] = site, ["Orbit:Commercial:PayPal:TestApiBaseUrl"] = test
    };
    ServiceProvider Build(string environment, Dictionary<string, string?> values)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<OrbitIdentityContext>(o => o.UseSqlServer("Server=tcp:127.0.0.1,1;Database=NoDatabaseOnPurpose"));
        services.AddOrbitCommercialSystem(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), new TestEnvironment(environment));
        return services.BuildServiceProvider();
    }
    Check(Throws(() => Build("Production", PayPal())), "PayPal Sandbox is refused in Production");
    Check(Throws(() => Build("Staging", PayPal())), "PayPal Sandbox is refused in Staging");
    Check(Throws(() => Build("Development", PayPal(secret: ""))), "PayPal without a secret is refused at startup");
    Check(Throws(() => Build("Development", PayPal(site: "http://orbit.example"))), "a return address without https is refused");
    Check(Throws(() => Build("Development", PayPal(test: "http://127.0.0.1:9"))), "the PayPal stand-in address is refused outside AreaMigrationTest");
    Check(Throws(() => Build("AreaMigrationTest", PayPal(test: "https://pay.example"))), "the PayPal stand-in must be on this computer");
    Check(Throws(() => PaymentProviderSelection.ResolveAll("PayPalSandbox,Simulated", new TestEnvironment("Development"))),
        "the simulated provider can never sit beside a real one");
    Check(PaymentProviderSelection.ResolveAll("PayPalSandbox, JopaccSandbox", new TestEnvironment("Development")).SequenceEqual(["PayPalSandbox", "JopaccSandbox"]),
        "PayPal and JoPACC can be offered together, in the configured order");

    // The encrypted credential file: a made-up pair, encrypted for this Windows account like Set-PayPalSandbox.ps1 does.
    var file = Path.Combine(Path.GetTempPath(), $"orbit-paypal-check-{Guid.NewGuid():N}.clixml");
    var hidden = Convert.ToHexString(System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.Unicode.GetBytes("made-up-secret"), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
    void Store(string secret) => File.WriteAllText(file, "<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\"><Obj RefId=\"0\"><MS><S N=\"ClientId\">made-up-id</S><SS N=\"Secret\">" + secret + "</SS></MS></Obj></Objs>");
    var fromFile = PayPal(id: "", secret: "");
    fromFile["Orbit:Commercial:PayPal:CredentialFile"] = file;
    IPaymentProvider Default(ServiceProvider built) { using (built) using (var s = built.CreateScope()) return s.ServiceProvider.GetRequiredService<PaymentProviders>().Default; }
    try
    {
        Check(Default(Build("Development", fromFile)) is UnavailablePaymentProvider, "a missing credential file switches online payment off, without a simulated fallback");
        Store("00FF00FF");
        Check(Default(Build("Development", fromFile)) is UnavailablePaymentProvider, "a secret of another Windows account switches online payment off");
        Store(hidden);
        Check(Default(Build("Development", fromFile)) is PayPalSandboxPaymentProvider, "PayPal Sandbox works from the encrypted credential file");
        using var stored = Build("Development", fromFile);
        var options = stored.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayPalOptions>>().Value;
        Check(options is { ClientId: "made-up-id", Secret: "made-up-secret" }, "the pair is decrypted as it was stored");
        Check(Throws(() => Build("AreaMigrationTest", fromFile)), "the credential file is only read in Development");
        Check(Throws(() => Build("Production", fromFile)), "and never makes PayPal Sandbox available in Production");
    }
    finally { File.Delete(file); }
    using var root = Build("Development", PayPal());
    using var scope = root.CreateScope();
    Check(scope.ServiceProvider.GetRequiredService<PaymentProviders>().Default is PayPalSandboxPaymentProvider, "PayPal Sandbox is registered in Development");
    Check(new PayPalOptions().ApiBase.Host == "api-m.sandbox.paypal.com", "PayPal calls go to the sandbox host by default");
}

Console.WriteLine($"{passed} payment provider policy checks passed.");

sealed class TestEnvironment(string name) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = name;
    public string ApplicationName { get; set; } = "Orbit.Web";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

/// <summary>Counts every attempt to open a database connection.</summary>
sealed class ConnectionCounter : DbConnectionInterceptor
{
    public int Openings;

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData,
        InterceptionResult result)
    {
        Interlocked.Increment(ref Openings);
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
        ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Openings);
        return ValueTask.FromResult(result);
    }
}
