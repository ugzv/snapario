// Everything around the demo Mac. Without it the page still reads: nothing waits to arrive, the
// editor shows a finished picture, the pile is already tidy and the command can be selected.
import { $, $$, el, place, still, cover, picture, Shelf, sampleShelf } from "./shelf.js";
import { suggestedBuild } from "./downloads.js";

const clamp = (value, low = 0, high = 1) => Math.min(Math.max(value, low), high);

/** Calls `enter` the first time `node` is on screen, or within `margin` of it. */
function once(node, enter, threshold = 0.4, margin = "0px") {
  const observer = new IntersectionObserver(([entry]) => {
    if (!entry.isIntersecting) return;
    observer.disconnect();
    enter();
  }, { threshold, rootMargin: margin });
  observer.observe(node);
}

/* ---------- The header: clear at the top, then marking the section being read ---------- */

const header = $(".top");
const nav = $(".nav", header);
const navLinks = $$("a", nav);
const sections = navLinks.map((link) => link.hash ? $(link.hash) : null);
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
    if (!sections[i]) return false;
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

/* ---------- Downloads and sharing ---------- */

suggestedBuild(navigator).then((build) => {
  if (!build) return;
  document.body.dataset.device = build;
  if (build === "mobile") {
    // No installer runs on a phone, so sharing the link leads and they step back.
    for (const button of $$("#download [data-build]")) button.classList.remove("btn-accent");
    return;
  }
  if (build !== "mac") {
    for (const node of $$("[data-on]")) node.hidden = node.dataset.on !== "windows";
    if (!pickedKeys) {
      windowsKeys.checked = true;
      light(activeShortcut);
    }
  }

  const selected = $(`#download [data-build="${build}"]`);
  // The hero has room for one Windows button. Keep the other installer one click away.
  if (build === "arm64") {
    const x64 = $('.hero [data-build="x64"]');
    const other = $(".other-windows a");
    other.href = x64.href;
    other.textContent = "Windows x64";
    x64.replaceWith(selected.cloneNode(true));
  }
  for (const button of $$("[data-build]")) {
    if (button.dataset.build === build) button.parentElement.prepend(button);
    else button.classList.remove("btn-accent");
  }

  const shortcut = $(".btn", header);
  shortcut.href = selected.href;
  shortcut.title = selected.textContent.trim();
  shortcut.setAttribute("aria-label", shortcut.title);
  shortcut.prepend($(".ico", selected).cloneNode(true));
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

/* ---------- The editor: each tool shows the picture as the app draws it ---------- */

const editor = $("[data-editor]");
const stage = $("[data-stage]", editor);
const sayLine = $("[data-editor-say]", editor);
const looks = $("[data-looks]", editor);
const toolButtons = $$("[data-tool]", editor);
const lookButtons = $$("[data-look]", looks);
// What the app's own bar says for each tool.
const hints = {
  mark: "Click or drag over anything, and type what you want to say.",
  arrow: "Click where it should point, and type what you want to say.",
  hide: "Click or drag over anything to hide it.",
  crop: "The original stays on the shelf.",
};
let look = "adaptive";
let turn = 0; // A later choice wins over a picture still loading.
let showing = "arrow";

/** Fades to the picture `name`, once it is there to fade to. */
async function showMade(name) {
  if (name === showing) return;
  showing = name;
  const mine = ++turn;
  const old = $$("img", stage);
  const next = old.at(-1).cloneNode();
  next.src = `/assets/made/edit-${name}.webp`;
  next.alt = "The sample listing as this tool leaves it";
  next.loading = "eager";
  await next.decode().catch(() => {});
  if (mine !== turn) return;
  stage.append(next);
  if (still) return old.forEach((image) => image.remove());
  next.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 320, easing: "ease-out" }).finished.then(() => old.forEach((image) => image.remove()));
}

function useTool(tool) {
  for (const button of toolButtons) button.setAttribute("aria-pressed", String(button.dataset.tool === tool));
  const background = tool === "background";
  looks.hidden = !background;
  sayLine.hidden = background;
  if (!background) sayLine.textContent = hints[tool];
  showMade(background ? (look === "adaptive" ? "hide" : look) : tool);
}

function useLook(name) {
  look = name;
  for (const button of lookButtons) button.setAttribute("aria-pressed", String(button.dataset.look === name));
  $("[data-tool-look]", editor).src = $(`[data-look="${name}"] img`, looks).src;
  useTool("background");
}

let editing = 0; // The visitor, or a newer show, ends the one that is playing.
for (const button of toolButtons) button.addEventListener("click", () => useTool(button.dataset.tool));
for (const button of lookButtons) button.addEventListener("click", () => useLook(button.dataset.look));
for (const type of ["pointerdown", "keydown"]) editor.addEventListener(type, () => editing++);

if (!still) {
  // Nearly there: start from the untouched picture, and fetch the ones the show goes through.
  once(editor, () => {
    showMade("plain");
    for (const name of ["mark", "hide", "ember", "tide"]) new Image().src = `/assets/made/edit-${name}.webp`;
  }, 0, "600px");
  once(editor, async () => {
    const mine = ++editing;
    const steps = [[900, () => useTool("mark")], [2200, () => useTool("arrow")], [2200, () => useTool("hide")], [2200, () => useLook("ember")], [1500, () => useLook("tide")], [1500, () => useLook("adaptive")]];
    for (const [ms, step] of steps) {
      await new Promise((done) => setTimeout(done, ms));
      if (mine !== editing) return;
      step();
    }
  }, 0.6);
}

/* ---------- Shelf ---------- */

const shelfRoot = $("[data-shelf-story]");
const widthFor = () => clamp(shelfRoot.parentElement.clientWidth - 40, 240, 328);
const shelf = new Shelf(shelfRoot, {
  ...sampleShelf({ youtube: true }),
  width: widthFor(),
  on: {
    hide: () => shelf.say("In the app, this hides the shelf."),
    capture: () => shelf.say("Try the screenshot demo at the top of the page."),
    record: () => shelf.say("In the app, this starts a recording."),
    more: () => shelf.say("In the app, this opens capture controls and settings."),
    send: () => shelf.say("In the app, drag this into a message."),
    combine: () => $(".compare").scrollIntoView(),
    copy: (items) => shelf.say(items.length > 1 ? `In the app, one paste now drops ${items.length > 2 ? "all " + items.length : "both"}.` : "In the app, this is ready to paste."),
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

// Once, it picks three pictures from three sets, unless the visitor is already at it.
if (!still) {
  let shelfTouched = false;
  for (const type of ["pointerdown", "keydown"]) shelfRoot.addEventListener(type, () => (shelfTouched = true));
  once(shelfRoot, async () => {
    for (const set of [...shelf.sets]) {
      await new Promise((done) => setTimeout(done, 1000));
      if (shelfTouched) return;
      shelf.toggle(set.items[0].id);
    }
  }, 0.7);
}

/* ---------- Compare ---------- */

const versus = $("[data-versus]");
const versusAt = $("[data-versus-at]", versus);
const slideTo = (value) => place(versus, { "--at": `${value}%` });
versusAt.addEventListener("input", () => slideTo(versusAt.value));
for (const button of $$("[data-mode]", versus)) {
  button.addEventListener("click", () => {
    for (const other of $$("[data-mode]", versus)) other.setAttribute("aria-pressed", String(other === button));
    for (const mode of ["changes", "row"]) versus.classList.toggle(mode, button.dataset.mode === mode);
  });
}

/* ---------- For people who build: what the agent is handed ---------- */

const sizes = { build: [480, 290], notifications: [400, 300], signup: [260, 320] };
const asks = {
  last: {
    found: [["build", "Terminal · 22m"], ["notifications", "figma.com · 1h"], ["signup", "figma.com · 1h"]],
    answer: "The build failed on line 42. The Invoice type has no “total” property.",
  },
  error: {
    found: [["build", "acme-api"]],
    answer: "In invoice.ts, line 42 reads “total”. Check whether the field was renamed on Invoice.",
  },
  form: {
    found: [["signup", "acme-web"]],
    answer: "The form asks for a name, work email and password. The button says “Continue”.",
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
const copyStatus = $("[data-copy-status]");
if (navigator.clipboard) {
  let reset;
  copyButton.hidden = false;
  copyButton.addEventListener("click", async () => {
    const command = $(".command code:not([hidden])");
    const keys = command.dataset.on === "windows" ? ["Ctrl+C", "Control C"] : ["⌘C", "Command C"];
    let label = "Copied";
    try {
      await navigator.clipboard.writeText(command.textContent.trim());
    } catch {
      label = `Press ${keys[0]}`;
      window.getSelection().selectAllChildren(command);
    }
    copyButton.textContent = label;
    copyStatus.textContent = label === "Copied" ? "Command copied" : `Select the command and press ${keys[1]}`;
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
  $("[data-hide-state]").textContent = on.details || on.people ? "Shared screenshot" : "On your screen";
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
const windowsKeys = $('[value="windows"]', keySection);
const shortcuts = $$(".shortcuts button", keySection);
const caps = $$(".board i", keySection);
let activeShortcut = shortcuts[0];
let pickedKeys = false;
let cycle;

function light(shortcut) {
  activeShortcut = shortcut;
  const combo = $(windowsKeys.checked ? ".win-keys" : ".mac-keys", shortcut);
  const lit = $$("kbd", combo).map(key => key.textContent);
  for (const other of shortcuts) other.classList.toggle("on", other === shortcut);
  for (const cap of caps) cap.classList.toggle("lit", lit.includes(cap.textContent));
}
keySection.addEventListener("change", () => {
  pickedKeys = true;
  clearInterval(cycle);
  light(activeShortcut);
});
for (const shortcut of shortcuts) {
  for (const type of ["pointerenter", "focus", "click"]) {
    shortcut.addEventListener(type, () => {
      clearInterval(cycle);
      light(shortcut);
    });
  }
}
light(activeShortcut);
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
