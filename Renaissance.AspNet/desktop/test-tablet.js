// Opens the tablet app in a real browser, the way a tablet does: first visit, then again with what it kept.
// Used by test-install.ps1 on GitHub. Arguments: address, picture.
const { chromium } = require("playwright-core");
const [address, picture] = process.argv.slice(2);

(async () => {
    const browser = await chromium.launch({ channel: "chrome" });
    const page = await browser.newPage({ viewport: { width: 900, height: 1100 } });
    const problems = [];
    page.on("pageerror", e => problems.push(e.message));
    page.on("console", m => m.type() === "error" && problems.push(m.text()));
    let answer = "";
    try {
        for (const visit of ["first", "again"]) {
            const start = Date.now();
            await page.goto(address);
            await page.waitForSelector("#org", { timeout: 60000 });
            answer = await page.inputValue("#org");
            console.log(`      ${visit} visit: login page after ${Date.now() - start} ms`);
            await page.waitForTimeout(3000);
        }
    } catch (e) {
        problems.push(e.message);
    }
    await page.screenshot({ path: picture });
    await browser.close();
    problems.forEach(p => console.log("      " + p.slice(0, 400)));
    process.exit(answer === "medreach" ? 0 : 1);
})();
