// Uses the app on an Android tablet the way an outreach does. The outreach computer runs on this machine, which the
// emulator reaches at 10.0.2.2. Arguments: folder for pictures.
const { _android: android } = require("playwright-core");
const { execFileSync } = require("child_process");
const fs = require("fs");

const pictures = process.argv[2], app = "org.ecews.medreach", server = "http://127.0.0.1:5280/api/";
const wait = ms => new Promise(r => setTimeout(r, ms));
const adb = (...args) => execFileSync("adb", args, { encoding: "utf8" });
let failed = 0, step = 0;
const check = (what, ok, more = "") => { if (!ok) failed++; console.log(ok ? "ok   " : "FAIL ", what, ok ? "" : more); };

async function call(method, path, body, token) {
    const reply = await fetch(server + path, {
        method, body: body && JSON.stringify(body),
        headers: { "content-type": "application/json", ...(token ? { authorization: "Bearer " + token } : {}) }
    });
    const text = await reply.text();
    if (!reply.ok) console.log("     ", method, path, reply.status, text.slice(0, 300));
    try { return JSON.parse(text); } catch { return text; }
}

async function until(what, seconds) {
    for (const end = Date.now() + seconds * 1000; Date.now() < end; await wait(1000)) {
        try { const got = await what(); if (got) return got; } catch { /* not yet */ }
    }
    return null;
}

(async () => {
    const admin = (await call("POST", "auth/login", { organizationCode: "medreach", userName: "admin", password: "Admin@123" })).token;
    const day = n => new Date(Date.now() + n * 864e5).toISOString().slice(0, 10);
    const trip = await call("POST", "care-programs", { name: "Tablet trip", programType: "Primary", outreachCode: "HIM9", startDate: day(0), endDate: day(4), patientIdMode: "AutoSerial", targetCommunity: "Uruk" }, admin);
    await call("POST", `care-programs/${trip.id}/activate`, null, admin);
    await call("PUT", `care-programs/${trip.id}/setup/connection`, { worksOffline: true }, admin);
    await call("POST", "users", { userName: "amina", fullName: "Amina Test", password: "River-stone-88", roleId: "a1000000-0000-0000-0000-000000000004", isActive: true, careProgramIds: [trip.id] }, admin);

    const [device] = await android.devices();
    console.log("      ", device.model(), "Android", (await device.shell("getprop ro.build.version.release")).toString().trim());
    device.setDefaultTimeout(60000);
    const picture = name => fs.writeFileSync(`${pictures}/${++step}-${name}.png`, execFileSync("adb", ["exec-out", "screencap", "-p"], { maxBuffer: 5e7 }));
    const problems = [];
    const open = async () => {
        adb("shell", "am", "start", "-W", "-n", `${app}/.MainActivity`);
        const page = await (await device.webView({ pkg: app })).page();
        page.on("pageerror", e => problems.push(e.message));
        page.on("console", m => m.type() === "error" && problems.push(m.text()));
        return page;
    };
    const queue = page => page.evaluate(() => medreachFieldStore.getAll());

    let page = await open();
    try {
        await page.waitForSelector("#org", { timeout: 90000 });
        check("opens at the login page, with medreach filled in", await page.inputValue("#org") === "medreach");
        picture("login");
        console.log("       sees", JSON.stringify(await page.evaluate(() => medreachDevice.near("HIM9"))));
        await page.fill("#username", "amina@HIM9");
        await page.fill("#password", "River-stone-88");
        // The simulated tablet sometimes loses its Wi-Fi for a moment. Then the app says so, and the person presses again.
        // Without such a loss it has to work at the first press.
        const onWifi = () => /inet 10\./.test(adb("shell", "ip -4 addr show wlan0 || true"));
        let calm = 0;
        check("the tablet is on the Wi-Fi", await until(() => (calm = onWifi() ? calm + 1 : 0) >= 8, 60));
        let inside = null;
        for (let press = 1; press <= 3 && !inside; press++) {
            let lost = false;
            await page.click(".field-login-submit");
            const answer = await until(async () => {
                lost = !onWifi() || lost;
                return page.evaluate(() => localStorage.getItem("mr.field.token") && !document.querySelector("#org") ? "inside"
                    : document.body.innerText.includes("No server was found") && !document.querySelector(".field-login-submit")?.disabled ? "none" : null);
            }, 90);
            inside = answer === "inside";
            console.log(`       press ${press}: ${answer}${lost ? ", the Wi-Fi was lost meanwhile" : ""}`);
            if (!inside && !lost) break;
            if (!inside) await until(onWifi, 60);
        }
        check("finds the outreach computer and signs in", inside, await page.evaluate(() => document.body.innerText.slice(0, 600)));
        check("remembers the computer", /10\.0\.2\.2:5280/.test(await page.evaluate(() => localStorage.getItem("mr.field.apiBaseUrl"))));
        check("a new tablet waits for approval", await until(() => page.evaluate(() => document.body.innerText.includes("waiting for administrator approval")), 30));
        picture("waits-for-approval");
        const tablets = await call("GET", "field-sync/devices", null, admin);
        await call("POST", `field-sync/devices/${tablets[0].deviceId}/authorize`, null, admin);
        const later = page.getByText("Maybe later");
        if (await later.count()) await later.click();
        const go = path => page.evaluate(path => Blazor.navigateTo(path), path);
        await go("sync");
        await page.locator("button", { hasText: "Refresh" }).click();
        await page.waitForTimeout(4000);
        await go("");
        check("outreach is on the tablet", await until(() => page.evaluate(() => document.body.innerText.includes("Tablet trip")), 40), await page.evaluate(() => document.body.innerText.slice(0, 600)));
        picture("home");

        adb("shell", "svc wifi disable");
        adb("shell", "svc data disable");
        check("knows that the network is gone", await until(() => page.evaluate(() => !navigator.onLine), 30));
        await go("register");
        const field = name => page.locator("label.field-field", { has: page.locator(".field-field-label", { hasText: new RegExp(`^${name} \\*$`) }) });
        await field("Full name").locator("input").fill("Nobong Offline");
        await field("Sex").locator("select").selectOption("Female");
        // Typed like a person does, with Save pressed straight after the age.
        await field("Age").locator("input").click();
        await page.keyboard.type("37");
        await page.evaluate(() => {
            window.presses = [];
            for (const kind of ["pointerdown", "pointerup", "click", "change", "submit"])
                document.addEventListener(kind, e => presses.push(`${kind}:${e.target.tagName}.${e.target.className}`), true);
        });
        const save = page.locator('button[type="submit"]', { hasText: "Save offline" });
        await save.click();
        const find = async () => (await queue(page)).find(x => x.displayName === "Nobong Offline" || x.patient?.fullName === "Nobong Offline");
        let saved = await until(find, 15);
        picture("register-offline");
        check("patient is saved without network, at the first press", saved?.status === "pending", JSON.stringify({
            saved, age: await field("Age").locator("input").inputValue().catch(() => "gone"),
            presses: await page.evaluate(() => presses), queue: await queue(page),
            text: await page.evaluate(() => document.body.innerText) }));

        // The same with a finger instead of a mouse.
        const touch = await page.context().newCDPSession(page);
        const tap = async what => {
            // Like a person: wait for the keyboard to finish moving the page, and press what can be seen.
            let spot, before = "";
            const ready = await until(async () => {
                spot = await what.evaluate(element => {
                    element.scrollIntoView({ block: "center", behavior: "instant" });
                    const box = element.getBoundingClientRect(), x = Math.round(box.x + box.width / 2), y = Math.round(box.y + box.height / 2);
                    return { x, y, height: innerHeight, seen: element.contains(document.elementFromPoint(x, y)) };
                });
                await page.waitForTimeout(700);
                const now = JSON.stringify(spot), still = now === before;
                before = now;
                return still && spot.seen;
            }, 20);
            check("can be pressed", ready, JSON.stringify(spot));
            await touch.send("Input.synthesizeTapGesture", { x: spot.x, y: spot.y, duration: 80, gestureSourceType: "touch" });
        };
        await field("Full name").locator("input").fill("Ebiere Touch");
        await field("Sex").locator("select").selectOption("Male");
        await tap(field("Age").locator("input"));
        await page.keyboard.type("45");
        await page.evaluate(() => { presses = []; });
        await tap(save);
        check("the same with a finger", await until(async () => (await queue(page)).length === 2, 15), JSON.stringify(await page.evaluate(() => presses)));
        await page.waitForTimeout(1500);
        check("one press saves once", (await queue(page)).length === 2);
        const full = await page.evaluate(() => innerHeight);
        await tap(field("Full name").locator("input"));
        const shrunk = await until(() => page.evaluate(full => innerHeight < full - 100, full), 10);
        console.log("       keyboard", shrunk ? "takes room" : "takes no room", full, await page.evaluate(() => innerHeight));
        picture("keyboard-open");
        adb("shell", "input", "keyevent", "111");
        check("the page fills the screen again when the keyboard closes", await until(() => page.evaluate(() => innerHeight > screen.height * 0.8), 10), await page.evaluate(() => `${innerHeight} of ${screen.height}`));
        await page.waitForTimeout(1500);
        picture("keyboard-closed");

        adb("shell", "am", "force-stop", app);
        await wait(2000);
        page = await open();
        const back = await until(() => page.evaluate(() => document.body.innerText.includes("Tablet trip") && !document.querySelector("#org")), 60);
        check("opens again without network, still signed in", back, await page.evaluate(() => document.body.innerText.slice(0, 600)));
        check("the patients are still there", (await queue(page)).filter(x => x.status === "pending").length === 2);
        picture("opened-without-network");

        // The app stays open behind another one, as when somebody presses Home.
        adb("shell", "svc wifi enable");
        adb("shell", "svc data enable");
        const sent = await until(async () => (all => all.length > 0 && all.every(x => x.status === "synced"))(await queue(page)), 150);
        check("sends by itself when the network is back", sent, JSON.stringify(await queue(page)));
        const text = JSON.stringify(await call("GET", "patients", null, admin));
        check("arrived once", text.split("Nobong Offline").length === 2 && text.split("Ebiere Touch").length === 2, text.slice(0, 500));

        await go("triage");
        await page.waitForTimeout(3000);
        picture("triage");
        adb("shell", "input", "keyevent", "4");
        check("the back button goes back", await until(() => page.evaluate(() => !location.pathname.includes("triage")), 10), await page.evaluate(() => `${location.pathname} ${history.length}`));

        await go("device");
        check("shows its version", await until(() => page.evaluate(() => /MedReach app, version 1\.3\.\d+/.test(document.body.innerText)), 15));
        adb("shell", "settings put system accelerometer_rotation 0");
        adb("shell", "settings put system user_rotation 1");
        await page.waitForTimeout(3000);
        check("turning the tablet keeps the page", await page.evaluate(() => location.pathname.endsWith("device")));
        picture("turned");

        await page.evaluate(() => medreachFieldStore.exportJson());
        check("export asks where to save", await until(() => /documentsui/.test(adb("shell", "dumpsys activity activities | grep -i resumedactivity")), 15));
        picture("export");
    } catch (error) {
        check("test ran to the end", false, error.stack.slice(0, 900));
        picture("stopped-here");
    }

    console.log("       messages:", [...new Set(problems)].map(p => p.slice(0, 200)).join("\n         ") || "none");
    console.log(failed ? `${failed} check(s) failed` : "All checks passed.");
    process.exit(failed ? 1 : 0);
})();
