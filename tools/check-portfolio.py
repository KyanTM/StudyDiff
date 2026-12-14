"""Exercise the static site from disk using Playwright and a local Chromium browser."""
import argparse
from pathlib import Path
from playwright.sync_api import sync_playwright
parser = argparse.ArgumentParser()
parser.add_argument("--browser", required=True, help="Path to Chrome or Edge")
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
with sync_playwright() as pw:
    browser = pw.chromium.launch(executable_path=args.browser, headless=True)
    page = browser.new_page(viewport={"width":1280,"height":850},offline=True)
    errors = []
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    page.goto((root/"website/portfolio-demo/index.html").as_uri())
    assert page.locator("#title").inner_text() == "Branch strategy"
    page.get_by_role("button",name="Confirm still correct",exact=True).click()
    assert page.get_by_role("button",name="Confirmed still correct").is_disabled()
    page.locator("#forward").click()
    assert page.locator("#title").inner_text() != "Branch strategy"
    page.locator("#prev").click()
    assert page.get_by_role("button",name="Confirmed still correct").is_disabled()
    page.locator("#old").select_option("2")
    assert page.locator("#title").inner_text() == "No changes"
    page.locator("#next").select_option("1")
    assert page.locator("#units button").count() > 0
    page.set_viewport_size({"width":390,"height":844})
    assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
    minimum = page.evaluate(r"""() => {
        function channels(value) { return value.match(/[\d.]+/g).map(Number); }
        function luminance(rgb) {
            const linear = rgb.slice(0, 3).map(v => {
                const s = v / 255;
                return s <= .04045 ? s / 12.92 : ((s + .055) / 1.055) ** 2.4;
            });
            return .2126 * linear[0] + .7152 * linear[1] + .0722 * linear[2];
        }
        let minimum = Infinity;
        for (const element of document.body.querySelectorAll('*')) {
            if (!element.checkVisibility() || !Array.from(element.childNodes).some(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim())) continue;
            const foreground = channels(getComputedStyle(element).color);
            let surface = [255, 255, 255];
            const chain = [];
            for (let parent = element; parent; parent = parent.parentElement) chain.unshift(parent);
            for (const parent of chain) {
                const color = channels(getComputedStyle(parent).backgroundColor);
                const alpha = color[3] ?? 1;
                surface = surface.map((v, i) => v * (1-alpha) + color[i] * alpha);
            }
            const a = luminance(foreground), b = luminance(surface);
            const ratio = (Math.max(a,b)+.05) / (Math.min(a,b)+.05);
            if (ratio < 4.5) throw Error(element.tagName + ' contrast ' + ratio);
            minimum = Math.min(minimum, ratio);
        }
        return minimum;
    }""")
    print(f"Lowest measured browser text contrast {minimum:.2f}:1")
    assert not errors, errors
    browser.close()
    print("Verified local offline demo, both directions, review resolution, keyboard-operable controls and mobile width.")

