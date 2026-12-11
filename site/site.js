// Everything around the demo Mac. Without it the page still reads: nothing waits to arrive, the
// story stacks, the pile is already tidy and the command can be selected.
import { $, $$, el, place, still, cover, picture, markNodes, Shelf, sampleShelf } from "./shelf.js";

const clamp = (value, low = 0, high = 1) => Math.min(Math.max(value, low), high);

/** Calls `enter` the first time `node` is on screen. */
function once(node, enter, threshold = 0.4) {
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
const navLinks = $$("a", nav);
const sections = navLinks.map((link) => $(link.hash));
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
  const found = navLinks.find((link, i) => {
    const box = sections[i].getBoundingClientRect();
    return box.top <= line && box.bottom > line;
  });
  if (found === reading) return;
  reading?.removeAttribute("aria-current");
  found?.setAttribute("aria-current", "true");
  reading = found;
  aim(found);
}
addEventListener("scroll", follow, { passive: true });
addEventListener("resize", () => aim(reading));
for (const link of navLinks) link.addEventListener("pointerenter", () => aim(link));
nav.addEventListener("pointerleave", () => aim(reading));
follow();

/* ---------- Arriving: what is still below the screen comes in as it is reached ---------- */

if (!still) {
  const arriving = new IntersectionObserver((entries) => {
    entries.filter((entry) => entry.isIntersecting).forEach(({ target }, i) => {
      arriving.unobserve(target);
      place(target, { "--delay": `${i * 0.09}s` });
      target.classList.replace("pre", "in");
    });
  }, { rootMargin: "0px 0px -10% 0px" });
  for (const node of $$("[data-reveal]")) {
    if (node.getBoundingClientRect().top < innerHeight * 0.9) continue;
    node.classList.add("pre");
    arriving.observe(node);
  }
}

/* ---------- A phone cannot install it, but it can send the link to the Mac ---------- */

for (const link of $$("[data-send]")) {
  link.addEventListener("click", async (event) => {
    if (!navigator.share) return; // The link itself writes an email.
    event.preventDefault();
    try {
      await navigator.share({ title: "Snapario", text: "Snapario, the screenshot shelf for Mac", url: "https://snapario.com/" });
    } catch (error) {
      if (error.name !== "AbortError") location.href = link.href;
    }
  });
}

/* ---------- The story: words scroll past one stage ---------- */

const story = $("[data-story]");
const stage = $("[data-story-stage]");
const steps = $$("[data-step]", story);
const arts = steps.map((step) => $("[data-art]", step));
const wide = matchMedia("(min-width: 981px) and (min-height: 640px)");
const pinned = () => story.classList.contains("pinned");
let current = -1;

// Each picture hears "shown" when the visitor gets to it.
const atMiddle = new IntersectionObserver((entries) => {
  for (const entry of entries) {
    if (!entry.isIntersecting || !pinned()) continue;
    const index = steps.indexOf(entry.target);
    if (index === current) continue;
    current = index;
    arts.forEach((art, i) => art.classList.toggle("on", i === index));
    arts[index].dispatchEvent(new Event("shown"));
  }
}, { rootMargin: "-50% 0px -50% 0px" });
const inView = new IntersectionObserver((entries) => {
  for (const entry of entries) if (entry.isIntersecting && !pinned()) entry.target.dispatchEvent(new Event("shown"));
}, { threshold: 0.5 });

function arrange() {
  story.classList.toggle("pinned", wide.matches);
  arts.forEach((art, i) => (wide.matches ? stage : steps[i]).append(art));
  current = -1;
  arts.forEach((art, i) => art.classList.toggle("on", i === 0));
}
arrange();
wide.addEventListener("change", arrange);
steps.forEach((step) => atMiddle.observe(step));
arts.forEach((art) => inView.observe(art));

/* ---------- Capture: mark the frozen screen ---------- */

const frozen = $("[data-frozen]");
const frozenMarks = $("[data-frozen-marks]");
const frozenSay = $("[data-frozen-say]");
let marks = []; // As shares of the picture, so they hold when it is resized.
let touched = false;
let sayTimer;

function drawMarks(draft) {
  const w = frozen.clientWidth;
  const h = frozen.clientHeight;
  const all = draft ? [...marks, draft] : marks;
  frozenMarks.replaceChildren(...markNodes(all.map((m) => ({ x: m.x * w, y: m.y * h, w: m.w * w, h: m.h * h }))));
  clearTimeout(sayTimer);
  frozenSay.textContent = marks.length ? `${marks.length} marked` : "Drag a box, or click a spot";
}

const shareAt = (event) => {
  const r = frozen.getBoundingClientRect();
  return { x: clamp((event.clientX - r.left) / r.width), y: clamp((event.clientY - r.top) / r.height) };
};
const boxFrom = (a, b) => ({ x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(a.x - b.x), h: Math.abs(a.y - b.y) });

frozen.addEventListener("pointerdown", (event) => {
  if (event.button !== 0) return;
  touched = true;
  const start = shareAt(event);
  const moved = (e) => drawMarks(boxFrom(start, shareAt(e)));
  const ended = (e) => {
    removeEventListener("pointermove", moved);
    removeEventListener("pointerup", ended);
    removeEventListener("pointercancel", ended);
    if (e.type === "pointercancel") return drawMarks();
    const box = boxFrom(start, shareAt(e));
    marks.push(box.w * frozen.clientWidth > 6 && box.h * frozen.clientHeight > 6 ? box : { ...start, w: 0, h: 0 });
    drawMarks();
  };
  addEventListener("pointermove", moved);
  addEventListener("pointerup", ended);
  addEventListener("pointercancel", ended);
});

$("[data-frozen-bar]").addEventListener("click", (event) => {
  const act = event.target.closest("[data-act]")?.dataset.act;
  if (!act) return;
  touched = true;
  if (act === "undo") marks.pop();
  if (act === "cancel") marks = [];
  drawMarks();
  if (act === "copy") {
    frozenSay.textContent = marks.length ? `Copied with ${marks.length} marked` : "Copied";
    sayTimer = setTimeout(drawMarks, 2000);
  }
});

/** Where a part of the frozen page is, as a mark round it. */
function around(node, by = 4) {
  let x = -by;
  let y = -by;
  for (let n = node; n && n !== frozen; n = n.offsetParent) {
    x += n.offsetLeft;
    y += n.offsetTop;
  }
  const w = frozen.clientWidth;
  const h = frozen.clientHeight;
  return { x: x / w, y: y / h, w: (node.offsetWidth + by * 2) / w, h: (node.offsetHeight + by * 2) / h };
}

arts[0].addEventListener("shown", () => {
  const seeds = [$(".mini-menu li.on", frozen), $(".mini-tip", frozen)];
  seeds.forEach((node, i) => setTimeout(() => {
    if (touched) return;
    marks.push(around(node));
    drawMarks();
  }, still ? 0 : 600 + i * 700));
}, { once: true });
addEventListener("resize", () => drawMarks());

/* ---------- Shelf ---------- */

const shelfRoot = $("[data-shelf-story]");
const widthFor = () => clamp(arts[1].clientWidth - 40, 240, 328);
const shelf = new Shelf(shelfRoot, {
  ...sampleShelf({ youtube: true }),
  width: widthFor(),
  on: {
    hide: () => shelf.say("In the app this puts the shelf away."),
    capture: () => shelf.say("Try a capture on the Mac at the top."),
    record: () => shelf.say("Recording is shown further down."),
    more: () => shelf.say("In the app: capture, record, clear and settings."),
    send: () => shelf.say("In the app, drag it to where it belongs."),
  },
});
place(shelfRoot, { width: shelf.width });
addEventListener("resize", () => {
  const width = widthFor();
  if (width === shelf.width) return;
  shelf.width = width;
  place(shelfRoot, { width });
  shelf.render();
});

/* ---------- Context: the strip ---------- */

const stripSwitch = $("[data-strip-switch]");
const shared = $("[data-shared]");
stripSwitch.addEventListener("click", () => {
  const on = stripSwitch.getAttribute("aria-checked") !== "true";
  stripSwitch.setAttribute("aria-checked", String(on));
  shared.classList.toggle("bare", !on);
});

/* ---------- Record ---------- */

const recArt = arts[3];
const recStart = $("[data-rec-start]");
const recStop = $("[data-rec-stop]");
const recDrop = $("[data-rec-drop]");
const recTime = $("[data-rec-time]");
const recMeter = $("[data-rec-meter]");
const recSteps = $$("[data-rec-list] li");
const recStep = $("[data-rec-step]");
const recPage = $(".deploy", recArt);
const frames = $("[data-frames] div");
const framesSay = $("[data-frames-say]");
const LENGTH = 6000;
let recording = null;

function progress(ms) {
  const done = Math.min(Math.floor(ms / (LENGTH / recSteps.length)), recSteps.length);
  place(recMeter, { width: `${8 + 92 * clamp(ms / LENGTH)}%` });
  recSteps.forEach((step, i) => step.classList.toggle("done", i < done));
  recPage.classList.toggle("chosen", done > 0);
  recStep.textContent = done === recSteps.length ? "Done" : `Step ${done + 1} of ${recSteps.length}`;
  return done;
}

/** A key frame: the window as it is at a change. */
function keepFrame() {
  const copy = recPage.cloneNode(true);
  const frame = el("span", "frame", copy);
  frames.append(frame);
  if (frames.children.length > 4) frames.children[1].remove();
  place($("[data-rec-meter]", copy), { width: recMeter.style.width });
  place(copy, { width: recPage.offsetWidth, transform: `scale(${frame.clientWidth / recPage.offsetWidth})` });
}

function recordingState(on) {
  recArt.classList.toggle("recording", on);
  recStart.hidden = on;
  for (const node of [recTime, recStop, recDrop]) node.hidden = !on;
}

function stopRecording(words) {
  clearInterval(recording);
  recording = null;
  recordingState(false);
  framesSay.textContent = words;
}

recStart.addEventListener("click", () => {
  if (recording) return;
  const began = performance.now();
  let seen = -1;
  frames.replaceChildren();
  framesSay.textContent = "Recording. Each change becomes a key frame.";
  recordingState(true);
  const tick = () => {
    const ms = performance.now() - began;
    const done = progress(ms);
    if (done !== seen) {
      seen = done;
      keepFrame();
    }
    $("b", recTime).textContent = `0:${String(Math.floor(ms / 1000)).padStart(2, "0")}`;
    if (ms > LENGTH + 1200) stopRecording("Saved to the shelf and copied. Its key frames:");
  };
  recording = setInterval(tick, 100);
  tick();
});
recStop.addEventListener("click", () => stopRecording("Saved to the shelf and copied. Its key frames:"));
recDrop.addEventListener("click", () => {
  stopRecording("Thrown away. Nothing was saved.");
  frames.replaceChildren();
  progress(0);
});
if (!still) recArt.addEventListener("shown", () => recStart.click(), { once: true });

/* ---------- For people who build: what the agent is handed ---------- */

const sizes = { build: [480, 290], notifications: [400, 300], signup: [260, 320] };
const asks = {
  last: {
    found: [["build", "Terminal · 22m"], ["notifications", "figma.com · 1h"], ["signup", "figma.com · 1h"]],
    answer: "The newest is a build error: Invoice has no “total”. I’ll add it.",
  },
  error: {
    found: [["build", "Terminal · project acme-api"]],
    answer: "Line 42 of invoice.ts reads “total”, which Invoice does not declare. Adding it now.",
  },
  form: {
    found: [["signup", "figma.com · project acme-web"]],
    answer: "Found it. I’ll build the form with its name, email and password fields.",
  },
};
const session = $("[data-session]");
const sessionAsk = $("[data-session-ask]", session);
const sessionFound = $("[data-session-found]", session);
const sessionAnswer = $("[data-session-answer]", session);
let asking = 0;

function fitFound() {
  for (const thumb of $$(".thumb", sessionFound)) {
    const [w, h] = sizes[thumb.dataset.pic];
    cover(thumb.firstElementChild, w, h, thumb.clientWidth, thumb.clientHeight);
  }
}

function answer(key) {
  sessionFound.replaceChildren(...asks[key].found.map(([name, from]) => {
    const thumb = el("div", "thumb", picture(name));
    thumb.dataset.pic = name;
    return el("figure", "", thumb, el("figcaption", "", from));
  }));
  fitFound();
  sessionAnswer.textContent = asks[key].answer;
}

async function ask(button) {
  const token = ++asking;
  for (const other of $$("[data-ask]")) {
    other.classList.toggle("on", other === button);
    other.setAttribute("aria-pressed", String(other === button));
  }
  const words = button.textContent;
  if (still) {
    sessionAsk.textContent = words;
    return answer(button.dataset.ask);
  }
  sessionFound.replaceChildren();
  sessionAnswer.textContent = "";
  for (let i = 1; i <= words.length; i++) {
    sessionAsk.textContent = words.slice(0, i);
    await new Promise((done) => setTimeout(done, 28));
    if (token !== asking) return;
  }
  await new Promise((done) => setTimeout(done, 350));
  if (token === asking) answer(button.dataset.ask);
}

for (const button of $$("[data-ask]")) button.addEventListener("click", () => ask(button));
// Written out in the page for a visitor with no script; otherwise typed as it comes into view.
if (still) answer("last");
else {
  sessionAnswer.textContent = "";
  once(session, () => ask($('[data-ask="last"]')), 0.15);
}
addEventListener("resize", fitFound);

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
      window.getSelection().selectAllChildren(command);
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

/* ---------- Privacy ---------- */

const hideDemo = $("[data-hide]");
const toggles = $$("[data-toggle]", hideDemo);
const fields = $$("dd", hideDemo);
for (const field of fields) field.dataset.shown = field.textContent;
let hideTouched = false;

const scan = $(".scan", hideDemo);

function applyHiding() {
  let covered = false;
  const on = Object.fromEntries(toggles.map((t) => [t.dataset.toggle, t.getAttribute("aria-checked") === "true"]));
  for (const field of fields) {
    const hidden = field.hasAttribute("data-hide-people") ? on.people : on.details;
    const text = hidden ? field.dataset.hidden : field.dataset.shown;
    if (field.textContent === text) continue;
    field.textContent = text;
    field.classList.remove("changed");
    void field.offsetWidth; // Start the blur again.
    field.classList.add("changed");
    covered ||= hidden;
  }
  if (covered && !still) {
    const down = scan.parentElement.offsetHeight;
    scan.animate([{ opacity: 1, translate: "0 -90px" }, { opacity: 1, translate: `0 ${down}px` }], { duration: 750, easing: "ease-in-out" });
  }
  $("[data-hide-state]").textContent = on.details || on.people ? "What they get" : "On your screen";
}
for (const toggle of toggles) {
  toggle.addEventListener("click", () => {
    hideTouched = true;
    toggle.setAttribute("aria-checked", String(toggle.getAttribute("aria-checked") !== "true"));
    applyHiding();
  });
}
once(hideDemo, () => {
  toggles.forEach((toggle, i) => setTimeout(() => {
    if (hideTouched) return;
    toggle.setAttribute("aria-checked", "true");
    applyHiding();
  }, 1100 + i * 800));
}, 0.7);

/* ---------- Keyboard ---------- */

const keySection = $("[data-keys]");
const shortcuts = $$("[data-lights]", keySection);
const caps = $$("[data-k]", keySection);
let cycle;

function light(shortcut) {
  const lit = shortcut.dataset.lights.split(" ");
  for (const other of shortcuts) other.classList.toggle("on", other === shortcut);
  for (const cap of caps) cap.classList.toggle("lit", lit.includes(cap.dataset.k));
}
for (const shortcut of shortcuts) {
  for (const type of ["pointerenter", "focus", "click"]) {
    shortcut.addEventListener(type, () => {
      clearInterval(cycle);
      light(shortcut);
    });
  }
}
light(shortcuts[0]);
if (!still) {
  once(keySection, () => {
    let next = 1;
    cycle = setInterval(() => light(shortcuts[next++ % shortcuts.length]), 1700);
  });
}

/* ---------- The pile: a messy desktop that gathers itself ---------- */

const pile = $("[data-pile]");
if (!still) {
  const field = $("[data-field]", pile);
  const files = $$(".file", pile);
  // Where each one lies before it is tidied: a loose grid, mixed up, nothing on anything.
  const mixed = [7, 2, 10, 0, 5, 11, 3, 8, 1, 6, 9, 4];
  const nudge = [[-14, 4, -6], [12, -6, 4], [-5, 8, 3], [15, 2, -5], [-11, -4, 6], [8, 9, -3], [-3, -7, -4], [13, 5, 5], [-13, 6, 2], [4, -5, -6], [-8, 3, 5], [10, -2, -2]];
  const scatter = () => {
    const spread = Math.min(pile.clientWidth - 32, 1100);
    const columns = pile.clientWidth > 700 ? 4 : 3;
    const rows = Math.ceil(files.length / columns);
    const left = (field.offsetWidth - spread) / 2;
    files.forEach((file, i) => {
      const column = mixed[i] % columns;
      const row = Math.floor(mixed[i] / columns);
      const [x, y, turn] = nudge[i];
      // Offsets are from the tidy place, which `offsetLeft` and `offsetTop` still give.
      place(file, {
        "--dx": `${left + ((column + 0.5) * spread) / columns + x - file.offsetLeft - file.offsetWidth / 2}px`,
        "--dy": `${((row + 0.5) * field.offsetHeight) / rows + y - file.offsetTop - file.offsetHeight / 2}px`,
        "--r": `${turn}deg`,
        "--i": String(i),
      });
    });
  };
  scatter();
  pile.classList.add("messy");
  addEventListener("resize", scatter);
  // A moment to see the mess, then it gathers.
  once(field, () => setTimeout(() => pile.classList.remove("messy"), 900), 0.75);
}

/* ---------- The close: the capture settles onto its box ---------- */

const end = $("[data-end]");
if (!still) {
  end.classList.add("waiting");
  once(end, () => end.classList.remove("waiting"), 0.45);
}
