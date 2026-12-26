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
  if (build === "mobile") {
    // A phone has no use for an installer: its button sends the page to the computer.
    const send = $(".btn", header);
    send.href = $("[data-send]").href;
    send.textContent = "Send to computer";
    share(send);
    return;
  }
  if (build !== "mac" && !pickedKeys) windowsKeys.checked = true;

  const selected = $(`#download [data-build="${build}"]`);
  // The opening has one button. All three are in the download section, the right one first and bright.
  if (build === "arm64") $('.hero [data-build="x64"]').href = selected.href;
  selected.parentElement.prepend(selected);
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

function share(link) {
  link.addEventListener("click", async (event) => {
    if (!navigator.share) return; // The link itself writes an email.
    event.preventDefault();
    try {
      await navigator.share({ title: "Snapario", text: "Snapario, the screenshot app for Mac and Windows", url: "https://snapario.com/" });
    } catch (error) {
      if (error.name !== "AbortError") location.href = link.href;
    }
  });
}
for (const link of $$("[data-send]")) share(link);

/* ---------- What it was like before ---------- */

const before = $("[data-before]");
if (!still && before.getBoundingClientRect().top > innerHeight) {
  before.classList.add("pre");
  // The Mac's list and the PC's are as long as each other.
  for (const list of $$(".old", before)) $$("s", list).forEach((step, i) => place(step, { "transition-delay": `${0.35 + i * 0.42}s` }));
  place($(".new", before), { "transition-delay": "3.1s" });
  once(before, () => before.classList.replace("pre", "in"), 0.45);
}

/* ---------- The film: by itself without sound, once, and from the start with sound ---------- */

const film = $("[data-film]");
const video = $("video", film);
const withSound = $("[data-film-sound]");
video.controls = false;
withSound.hidden = false;
function playWithSound() {
  video.controls = true;
  video.muted = false;
  video.currentTime = 0;
  video.play();
}
withSound.addEventListener("click", playWithSound);
// Once it has its controls, a click on it is theirs.
video.addEventListener("click", () => !video.controls && playWithSound());
if (!still) {
  once(film, () => {
    if (video.controls) return;
    video.muted = true;
    video.play().catch(() => {}); // A phone saving power says no: the picture and the button stay.
  }, 0.6);
}

/* ---------- Backgrounds: the colours pour out of each photo ---------- */

const pour = $("[data-pour]");
if (!still) {
  pour.classList.add("pre");
  once(pour, () => pour.classList.replace("pre", "in"), 0.6);
}

/* ---------- Compare ---------- */

const versus = $("[data-versus]");
const versusAt = $("[data-versus-at]", versus);
// The handle stays whole at either end.
const slideTo = (value) => place(versus, { "--at": `clamp(32px, ${value}%, 100% - 32px)` });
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
once($(".order", demo), () => {
  toggles.forEach((toggle, i) => setTimeout(() => {
    // A switch that is not shown is for the other system.
    if (hideTouched || !toggle.offsetParent) return;
    toggle.setAttribute("aria-checked", "true");
    applyHiding();
  }, 1500 + i * 1300));
}, 0.7);

/* ---------- The rest of it: each line does what it says once, and again when pointed at ---------- */

const sleep = (ms) => new Promise((done) => setTimeout(done, ms));
const extras = {
  async name(act) {
    const now = $("[data-now]", act);
    const words = (now.dataset.words ??= now.textContent);
    act.classList.add("fresh");
    now.textContent = "";
    await sleep(900);
    act.classList.remove("fresh");
    await sleep(350);
    for (let i = 1; i <= words.length; i++) {
      now.textContent = words.slice(0, i);
      await sleep(45);
    }
  },
  async film(act) {
    const clock = $("[data-clock]", act);
    for (let i = 0; i <= 7; i++) {
      clock.textContent = `0:0${i}`;
      if (i < 7) await sleep(1000);
    }
  },
};
if (!still) {
  for (const line of $$("[data-act-out]")) {
    const act = $(".act", line);
    let busy = true; // Until it has played by itself.
    const perform = async () => {
      busy = true;
      line.classList.remove("go", "wait");
      void line.offsetWidth; // Start its motion again.
      line.classList.add("go");
      await Promise.all([sleep(2600), extras[line.dataset.actOut]?.(act)]);
      busy = false;
    };
    line.classList.add("go", "wait");
    once(act, perform, 0.9);
    line.addEventListener("pointerenter", (event) => event.pointerType !== "touch" && !busy && perform());
  }
}

/* ---------- For people who build ---------- */

const session = $("[data-session]");
if (!still) {
  const answer = $("[data-session-answer]", session);
  const words = answer.textContent;
  place(answer, { "min-height": `${answer.offsetHeight}px` });
  answer.textContent = "";
  once(answer, async () => {
    await sleep(500);
    for (let i = 2; i <= words.length + 1; i += 2) {
      answer.textContent = words.slice(0, i);
      await sleep(26);
    }
  }, 1);
}

const copyButton = $("[data-copy]");
const copyStatus = $("[data-copy-status]");
if (navigator.clipboard) {
  let reset;
  copyButton.hidden = false;
  copyButton.addEventListener("click", async () => {
    const command = $$(".command code").find((code) => code.offsetWidth);
    const [keys, spoken] = command.matches(".on-win") ? ["Ctrl+C", "Control C"] : ["⌘C", "Command C"];
    let label = "Copied";
    try {
      await navigator.clipboard.writeText(command.textContent.trim());
    } catch {
      label = `Press ${keys}`;
      getSelection().selectAllChildren(command);
    }
    copyButton.textContent = label;
    copyStatus.textContent = label === "Copied" ? "Command copied" : `Select the command and press ${spoken}`;
    clearTimeout(reset);
    reset = setTimeout(() => {
      copyButton.textContent = "Copy";
      copyStatus.textContent = "";
    }, 2000);
  });
}
