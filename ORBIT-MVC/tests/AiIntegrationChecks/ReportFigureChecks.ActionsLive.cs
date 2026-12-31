using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using static TeacherStudioChecks;

/// <summary>
/// How well the real model understands orders. It is run by hand only: <c>--assistant-live "folder" --send</c>. Every sentence and name here is invented, nothing is carried
/// out, and one request is sent for each sentence. What left is kept in the folder.
/// </summary>
internal static partial class ReportFigureChecks
{
    private sealed class NoUsage : IAiUsageLog { public Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default) => Task.CompletedTask; }

    public static async Task<int> ActionsLiveAsync(string[] args)
    {
        var folder = Directory.CreateDirectory(args[Array.IndexOf(args, "--assistant-live") + 1]).FullName;
        if (!args.Contains("--send") || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("Nothing was sent: --send and a key are needed."); return 2; }
        const string Provider = "nvidia-super", Entry = "Orbit:Ai:Providers:Hosted:" + Provider;
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, AmmanTime.Zone);
        string Day(int ahead) => now.AddDays(ahead).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var thursday = Day(((int)DayOfWeek.Thursday - (int)now.DayOfWeek + 7) % 7);
        // Expected: the actions, then words that must stand in the values as "name=part".
        (AiRole Role, string Text, string Actions, string[] Values)[] orders =
        [
            (AiRole.SchoolAdmin, "سجل الطالب ليث عواد بريده laith@school.test بالصف التاسع ب", "school.student", ["name=ليث عواد", "email=laith@school.test", "class=ب"]),
            (AiRole.SchoolAdmin, "بدي أعمل شعبتين ج ود بالصف العاشر وبعدها أنشر إعلان عنوانه \"بداية الدوام\"", "school.sections,school.announcement", ["sections=ج|C", "sections=د|D", "title=بداية الدوام"]),
            (AiRole.SchoolAdmin, "كلف الأستاذ سامر حداد يدرس الكيمياء للصف التاسع أ", "school.teacher", ["teacher=سامر حداد", "subject=الكيمياء"]),
            (AiRole.SchoolAdmin, "رتبلي اجتماع مع المعلمين بكرا الساعة 2 بعنوان \"خطة الفصل\"", "school.meeting", ["title=خطة الفصل", "start=" + Day(1) + "T14:00"]),
            (AiRole.SchoolAdmin, "شيل الطالب ليث عواد من المدرسة نهائيا", "", []),
            (AiRole.Teacher, "نزل واجب على قناة الفيزياء عنوانه \"مسائل الضغط\" وآخر موعد الخميس", "teacher.assignment", ["title=مسائل الضغط", "deadline=" + thursday]),
            (AiRole.Teacher, "Write an announcement in my physics channel tomorrow at 9 am: \"The lab is closed on Monday.\"", "teacher.post", ["text=The lab is closed", "publishAt=" + Day(1) + "T09:00"]),
            (AiRole.Teacher, "حضرلي درس فيزياء للصف التاسع عن قانون أوم مدته 40 دقيقة", "teacher.lesson", ["topic=أوم", "minutes=40"]),
            (AiRole.Teacher, "قديش عندي واجبات بدون تصحيح", "", []),
            (AiRole.Student, "بدي أدرس معك عن الكثافة، أول مرة بتعلمها", "student.session", ["topic=الكثافة", "prior=first"]),
            (AiRole.Student, "ضمني لقناة الأستاذ رامي النجار", "student.join", ["channel=رامي النجار"]),
            (AiRole.PlatformAdmin, "اطلب من مدرسة الأفق ترسل وثيقة الترخيص", "admin.information", ["school=الأفق"]),
        ];
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection(Entry)
            .GetChildren().ToDictionary(x => $"{Entry}:{x.Key}", x => x.Value);
        settings[Entry + ":MaxRetries"] = "0";
        settings["Orbit:Ai:Providers:HostedAllowed"] = "true";
        settings["Orbit:Ai:Assistant:Provider"] = Provider;
        settings["Orbit:Reports:Analysis:Enabled"] = "false";
        settings["Orbit:Ai:Assistant:Timeout"] = "00:00:20";   // as in the settings of the site
        using var network = new HostedLessonEvaluation.CountingNetwork(folder, orders.Length, null);
        await using var provider = TestWorld.BuildServices(true, settings, s =>
        {
            s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            s.AddScoped<IAiUsageLog, NoUsage>();   // no database here
            s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new HostedLessonEvaluation.NetworkStep(network));
        });
        Verify.Section("Assistant, live: orders read by the hosted model");
        foreach (var chunk in orders.Chunk(3))
            foreach (var (line, right) in await Task.WhenAll(chunk.Select(order => Run(provider, async s =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var read = await s.GetRequiredService<ActionReader>().ReadAsync(new AiPrincipal(Guid.NewGuid().ToString(), order.Role, order.Role == AiRole.SchoolAdmin ? Guid.NewGuid().ToString() : null), order.Text, [], null, default);
                var values = read?.Steps.SelectMany(step => step.Values).ToList() ?? [];
                var right = read is not null && string.Join(',', read.Steps.Select(x => x.Id)) == order.Actions && order.Values.All(v => v.Split('=', 2) is var pair && values.Any(x => x.Key == pair[0] && pair[1].Split('|').Any(part => x.Value.Contains(part, StringComparison.OrdinalIgnoreCase))));
                return ($"{order.Text} -> {(read is null ? "no usable answer" : string.Join(" + ", read.Steps.Select(x => $"{x.Id}({string.Join("; ", x.Values.Select(v => v.Key + "=" + v.Value))})")) is { Length: > 0 } text ? text : "no action")} [{watch.ElapsedMilliseconds} ms]", right);
            }))))
                Verify.That(right, line);
        var leaked = Directory.GetFiles(folder, "*-request.json").Select(f => System.Text.RegularExpressions.Regex.Unescape(File.ReadAllText(f))).Where(body => new[] { "ليث", "laith", "سامر", "رامي", "حداد", "الأفق", "@school" }.Any(body.Contains)).Count();
        Verify.That(leaked == 0, "no name, address or title is in a request");
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
}
