const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");
const { chromium } = require(process.env.ORBIT_PW || "../../MASTER PIECE/node_modules/playwright");

module.exports = async ({sessions, anonymous, baseURL, school, foreignSchool, token}) => {
    const settings = "/settings/settings.html";
    const meeting = "/meetings/meeting.html";
    const unavailable = meeting + "?id=" + randomUUID();
    const dashboard = "/teacher-dashboard/teacher-dashboard.html";
    assert.equal((await anonymous.get(settings)).status(), 302);
    assert.equal((await anonymous.get(unavailable)).status(), 302);
    assert.equal((await anonymous.get("/admin/school-reviews")).status(), 302);
    for (const actor of [sessions.owner, sessions.teacher, sessions.manager]) {
        assert.equal((await actor.get(settings)).status(), 200);
        assert.equal((await actor.get(unavailable)).status(), 503);
        assert.equal((await actor.get(meeting + "?id=bad")).status(), 404);
        assert.match((await actor.get("/admin/school-reviews")).headers().location, /access-denied/);
    }
    const unauthorized = await sessions.manager.post("/admin/school-reviews/" + randomUUID() + "/approve", {
        form: {reason:"Synthetic authorization check", __RequestVerificationToken:await token(sessions.manager,"/login")}
    });
    assert.match(unauthorized.headers().location, /access-denied/);
    assert.equal((await sessions.teacher.get(meeting)).headers().location, "/meetings");
    assert.equal((await sessions.owner.get(meeting)).status(), 404);
    assert.equal((await sessions.owner.get("/teacher-profile/teaching-profile.html")).status(), 404);
    const management = "/school-management/school-management.html?schoolId=";
    assert.equal((await sessions.manager.get(management + school.slice(1,-1))).status(), 200);
    assert.match((await sessions.manager.get(management + foreignSchool.slice(1,-1))).headers().location,/access-denied/);

    const browser = await chromium.launch({channel:"msedge"});
    try {
        for (const width of [1440,390]) for (const theme of ["light","dark"]) {
            const context = await browser.newContext({ignoreHTTPSErrors:true, viewport:{width,height:900},
                storageState:await sessions.teacher.storageState()});
            try {
                await context.addInitScript(value => {
                    if (!localStorage.getItem("orbit.settings.appearance")) localStorage.setItem("orbit.settings.appearance", JSON.stringify(value));
                },theme);
                const page = await context.newPage();
                const failures = [];
                page.on("pageerror", error => failures.push(error.message));
                for (const [route, status] of [[settings,200],[dashboard,200],[unavailable,503]]) {
                    assert.equal((await page.goto(baseURL+route)).status(),status);
                    assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
                    assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
                    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
                    if (route === settings) {
                        const appearance = page.getByLabel("المظهر");
                        await appearance.selectOption(theme === "dark" ? "light" : "dark");
                        await page.getByRole("button",{name:"حفظ تفضيلات المتصفح"}).click();
                        assert.equal(await page.locator("body").getAttribute("data-theme"),theme === "dark" ? "light" : "dark");
                        await appearance.selectOption(theme);
                        await page.getByRole("button",{name:"حفظ تفضيلات المتصفح"}).click();
                        await page.getByRole("link",{name:"تفضيلات الإشعارات"}).click();
                        await page.waitForURL("**/account/notification-preferences");
                    }
                }
                assert.deepEqual(failures, []);
            } finally { await context.close(); }
        }
    } finally { await browser.close(); }
};

