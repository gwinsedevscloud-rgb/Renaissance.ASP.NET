// Older Android does not know the company behind the website's certificate, so the app has to bring it.
// Asks the website only which server to use, as the login page does. No account, no records.
const { _android: android } = require("playwright-core");
const { execFileSync } = require("child_process");
const fs = require("fs");

(async () => {
    const app = "org.ecews.medreach";
    const [device] = await android.devices();
    device.setDefaultTimeout(90000);
    execFileSync("adb", ["shell", "am", "start", "-W", "-n", `${app}/.MainActivity`]);
    const page = await (await device.webView({ pkg: app })).page();
    await page.waitForTimeout(15000);
    const where = "https://medreach.ecews.org/api/api/lan/where?code=";
    let answer;
    for (let i = 0; i < 4 && !/medreach/.test(answer); i++) {
        answer = await page.evaluate(async where => { try { return await (await fetch(where)).text(); } catch (e) { return String(e); } }, where);
    }
    const version = (await device.shell("getprop ro.build.version.release")).toString().trim();
    console.log("       Android", version, await page.evaluate(() => navigator.userAgent.match(/Chrome\/[\d.]+/)?.[0]), "|", await page.evaluate(() => document.body.innerText.slice(0, 200).replace(/\s+/g, " ")));
    const ok = /"app":"medreach"/.test(answer);
    console.log(ok ? "ok   " : "FAIL ", "reaches the website", answer);
    fs.writeFileSync(`${process.argv[2]}/online-android-${version}.png`, execFileSync("adb", ["exec-out", "screencap", "-p"], { maxBuffer: 5e7 }));
    process.exit(ok ? 0 : 1);
})().catch(e => { console.log("FAIL ", e.message.slice(0, 600)); process.exit(1); });
