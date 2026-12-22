// The parts of the page that are not the demo: the header, the downloads and the calmer sections.
import { $, $$, el, place, still } from "./shelf.js";
import { suggestedBuild } from "./downloads.js";

/** Calls `enter` the first time `node` is this much on screen. */
export function once(node, enter, threshold = 0.4) {
  const observer = new IntersectionObserver(([entry]) => {
    if (!entry.isIntersecting) return;
    observer.disconnect();
    enter();
  }, { threshold });
  observer.observe(node);
}

/* ---------- The header: clear at the top, then marking the section being read ---------- */

const header = $(".top");
const nav = $(".nav", header);
const links = $$("a", nav);
const sections = links.map((link) => (link.hash ? $(link.hash) : null));
const pill = el("i", "nav-pill");
nav.append(pill);
nav.classList.add("piloted");
let reading; // The link of the section under the middle of the screen, if one is.

function aim(link) {
  const shown = pill.classList.contains("on");
  if (link) {
    // Appearing, it is simply there; from then on it slides.
    if (!shown) place(pill, { transition: "none" });
    place(pill, { translate: `${link.offsetLeft}px 0`, width: link.offsetWidth });
    if (!shown) {
      void pill.offsetWidth;
      pill.style.removeProperty("transition");
    }
  }
  pill.classList.toggle("on", Boolean(link));
}
function follow() {
  header.classList.toggle("at-top", scrollY < 12);
  const line = innerHeight * 0.4;
  const found = links.find((link, i) => {
    const box = sections[i]?.getBoundingClientRect();
    return box && box.top <= line && box.bottom > line;
  });
  if (found === reading) return;
  reading?.removeAttribute("aria-current");
  found?.setAttribute("aria-current", "true");
  reading = found;
  aim(found);
}
addEventListener("scroll", follow, { passive: true });
addEventListener("resize", () => aim(reading));
for (const link of links) link.addEventListener("pointerenter", () => aim(link));
nav.addEventListener("pointerleave", () => aim(reading));
follow();

/* ---------- Downloads and sharing ---------- */

const windowsKeys = $('[data-keys] [value="windows"]');
let pickedKeys = false;
$("[data-keys]").addEventListener("change", () => (pickedKeys = true));

suggestedBuild(navigator).then((build) => {
  if (!build) return;
  document.body.dataset.device = build;
  if (build === "mobile") return;
  if (build !== "mac" && !pickedKeys) windowsKeys.checked = true;

  const selected = $(`#download [data-build="${build}"]`);
  // The opening has room for one Windows button. Keep the other installer one click away.
  if (build === "arm64") {
    const x64 = $('.hero [data-build="x64"]');
    const other = $(".other-windows a");
    other.href = x64.href;
    other.textContent = "Windows x64";
    x64.replaceWith(selected.cloneNode(true));
  }
  // The right one first, which is what makes it the bright one.
  for (const button of $$(`[data-build="${build}"]`)) button.parentElement.prepend(button);
  const shortcut = $(".btn", header);
  shortcut.href = selected.href;
  shortcut.title = selected.textContent.trim();
  shortcut.setAttribute("aria-label", shortcut.title);
});

// The links always work, even if GitHub is slow to report the version.
fetch("/release").then(async (response) => {
  if (!response.ok) return;
  const tag = (await response.text()).trim();
  if (tag) $("[data-release]").textContent = `Release notes (${tag})`;
}).catch(() => {});

for (const link of $$("[data-send]")) {
  link.addEventListener("click", async (event) => {
    if (!navigator.share) return; // The link itself writes an email.
    event.preventDefault();
    try {
      await navigator.share({ title: "Snapario", text: "Snapario, the screenshot shelf for Mac and Windows", url: "https://snapario.com/" });
    } catch (error) {
      if (error.name !== "AbortError") location.href = link.href;
    }
  });
}

/* ---------- What it was like before ---------- */

const before = $("[data-before]");
if (!still && before.getBoundingClientRect().top > innerHeight) {
  before.classList.add("pre");
  const steps = $$("s", before);
  steps.forEach((step, i) => place(step, { "transition-delay": `${0.35 + i * 0.42}s` }));
  place($(".new", before), { "transition-delay": `${0.5 + steps.length * 0.42}s` });
  once(before, () => before.classList.replace("pre", "in"), 0.45);
}

/* ---------- Compare ---------- */

const versus = $("[data-versus]");
const versusAt = $("[data-versus-at]", versus);
const slideTo = (value) => place(versus, { "--at": `${value}%` });
let slid = false;
versusAt.addEventListener("input", () => {
  slid = true;
  slideTo(versusAt.value);
});
if (!still) {
  once(versus, () => {
    // One sweep each way shows that it moves, unless the visitor is already at it.
    const start = performance.now();
    const sweep = (now) => {
      const t = Math.min((now - start) / 2600, 1);
      if (slid) return;
      const value = 50 + 24 * Math.sin(t * Math.PI * 2) * (1 - t * 0.35);
      slideTo(value);
      versusAt.value = value;
      if (t < 1) requestAnimationFrame(sweep);
    };
    setTimeout(() => requestAnimationFrame(sweep), 500);
  }, 0.55);
}

/* ---------- Privacy ---------- */

const demo = $("[data-private-demo]");
const toggles = $$("[data-toggle]", demo);
const marks = $$("mark", demo);
for (const mark of marks) mark.dataset.shown = mark.textContent;
let hideTouched = false;

function applyHiding() {
  const on = Object.fromEntries(toggles.map((t) => [t.dataset.toggle, t.getAttribute("aria-checked") === "true"]));
  for (const mark of marks) {
    const covered = "names" in mark.dataset ? on.names : on.details;
    const text = covered ? mark.dataset.hidden : mark.dataset.shown;
    if (mark.textContent === text) continue;
    mark.textContent = text;
    mark.classList.toggle("covered", covered);
    mark.classList.remove("changed");
    void mark.offsetWidth; // Start the blur again.
    mark.classList.add("changed");
  }
}
for (const toggle of toggles) {
  toggle.addEventListener("click", () => {
    hideTouched = true;
    toggle.setAttribute("aria-checked", String(toggle.getAttribute("aria-checked") !== "true"));
    applyHiding();
  });
}
once($(".switches", demo), () => {
  toggles.forEach((toggle, i) => setTimeout(() => {
    if (hideTouched) return;
    toggle.setAttribute("aria-checked", "true");
    applyHiding();
  }, 1200 + i * 1000));
}, 1);

/* ---------- For people who build ---------- */

const session = $("[data-session]");
if (!still) {
  const ask = $("[data-session-ask]", session);
  const after = $("[data-session-rest]", session);
  const words = ask.textContent;
  after.hidden = true;
  ask.textContent = "";
  once(session, async () => {
    for (let i = 1; i <= words.length; i++) {
      ask.textContent = words.slice(0, i);
      await new Promise((done) => setTimeout(done, 30));
    }
    setTimeout(() => (after.hidden = false), 450);
  }, 0.5);
}

const copyButton = $("[data-copy]");
const command = document.getElementById(copyButton.dataset.copy);
const copyStatus = $("[data-copy-status]");
if (navigator.clipboard) {
  let reset;
  copyButton.hidden = false;
  copyButton.addEventListener("click", async () => {
    let label = "Copied";
    try {
      await navigator.clipboard.writeText(command.textContent.trim());
    } catch {
      label = "Press ⌘C";
      getSelection().selectAllChildren(command);
    }
    copyButton.textContent = label;
    copyStatus.textContent = label === "Copied" ? "Command copied" : "Select the command and press Command C";
    clearTimeout(reset);
    reset = setTimeout(() => {
      copyButton.textContent = "Copy";
      copyStatus.textContent = "";
    }, 2000);
  });
}
