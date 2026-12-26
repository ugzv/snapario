// The page as a screen: one shelf and one chat at its edge, and anything on it can be taken,
// kept and dropped. It shows that once by itself, then the visitor does it.
import { $, $$, el, icon, place, still, cover, newItem, Shelf } from "./shelf.js";
import { boxOf, middle, mix, inside, sleep, tween, bezier, fly } from "./flight.js";
import { Picker, rectOf, levelsAt, subjectOf, shotOf, cutoutIn, linesIn } from "./capture.js";
import { once } from "./page.js";
import { startEditor } from "./editor.js";
import { startVanish } from "./vanish.js";

const sky = $("[data-sky]");
const shelfRoot = $("[data-shelf]");
const chatRoot = $("[data-chat]");
const shelfLink = $("[data-shelf-link]");
const wide = matchMedia("(min-width: 721px)");
const roomy = matchMedia("(min-width: 1081px)"); // Under this the shelf takes the smaller of the app's two sizes.
const touch = matchMedia("(hover: none) and (pointer: coarse)").matches;
const windows = () => /^(x64|arm64)$/.test(document.body.dataset.device ?? "");

/* ---------- The edge of the screen: open where the page talks about it, or when something lands ---------- */

// The stretches of the page that want it open. They end before the next headline comes up under it.
const stretches = [[$("[data-hero]"), $("#how")], [$("[data-end]"), $("[data-end]")]];

const edge = {
  here: false, // One of those is being read.
  beside: false, // The editor has stepped aside for it.
  until: { shelf: 0, chat: 0 },
  shut: false, // The visitor closed it, so it stays closed until they take something.
  pinned: false,

  settle() {
    const now = performance.now();
    const here = this.here && !this.shut;
    const shelfOpen = this.pinned || here || now < this.until.shelf;
    const chatOpen = (here && wide.matches) || now < this.until.chat;
    shelfRoot.classList.toggle("away", !shelfOpen || (!wide.matches && !shelf.items.length && !this.pinned));
    chatRoot.classList.toggle("away", !chatOpen);
    shelfLink.setAttribute("aria-expanded", String(!shelfRoot.classList.contains("away")));
    shelfLink.classList.toggle("waiting", shelf.items.some((item) => !item.used && !item.when));
    $("[data-count]", shelfLink).textContent = shelf.items.length;
    this.beside &&= shelfOpen;
    $(".edit").classList.toggle("sending", this.beside);
    clearTimeout(this.timer);
    const next = [this.until.shelf, this.until.chat].filter((t) => t > now);
    if (next.length) this.timer = setTimeout(() => this.settle(), Math.min(...next) - now + 20);
  },

  /** Opens `part` for a while. Gives how long it takes to be there. */
  open(part, ms = 7000) {
    const root = part === "shelf" ? shelfRoot : chatRoot;
    const was = root.classList.contains("away");
    this.until[part] = Math.max(this.until[part], performance.now() + ms);
    readAt = scrollY;
    this.settle();
    return was && !still ? 460 : 0;
  },

  look() {
    const here = stretches.some(([from, to]) => boxOf(from).y < innerHeight * 0.35 && to.getBoundingClientRect().bottom > innerHeight * 0.8);
    if (here === this.here) return;
    this.here = here;
    // Leaving a stretch that is about it, it goes too.
    if (!here) Object.assign(this, { shut: false, until: { shelf: 0, chat: 0 } });
    this.settle();
  },
};

// Away from where the page is about them, reading on puts them away. On a narrow screen the chat
// stands in front of the page, so there it always does.
let readAt = 0;
addEventListener("scroll", () => {
  edge.look();
  if (Math.abs(scrollY - readAt) < (wide.matches ? 260 : 120)) return;
  readAt = scrollY;
  if (wide.matches && !edge.here) edge.until = { shelf: 0, chat: 0 };
  else if (!wide.matches && edge.until.chat) edge.until.chat = 0;
  else return;
  edge.settle();
}, { passive: true });

// A pointer over either keeps both.
for (const root of [shelfRoot, chatRoot]) {
  root.addEventListener("pointermove", () => {
    if (performance.now() < edge.until.shelf) edge.until.shelf = Math.max(edge.until.shelf, performance.now() + 3000);
    if (performance.now() < edge.until.chat) edge.until.chat = Math.max(edge.until.chat, performance.now() + 3000);
  });
}

/* ---------- Sam ---------- */

const log = $("[data-log]", chatRoot);
const status = $("[data-status]", chatRoot);
const any = ["What am I looking at?", "Interesting.", "Is this about the goose?", "How are you doing this so fast?", "I still prefer the goose."];
const said = new Map(); // How many of each picture's answers were given.
let sent = 0;

function bubble(who, ...content) {
  const node = el("p", `bubble ${who} new-in`, ...content);
  log.append(node);
  log.scrollTop = log.scrollHeight;
  return node;
}

const chat = {
  turn: Promise.resolve(), // Sam answers one picture after another.

  answer(lines, wait = sleep) {
    this.turn = this.turn.then(async () => {
      for (const line of lines) {
        await wait(500);
        const typing = bubble("theirs typing", el("i"), el("i"), el("i"));
        status.textContent = "typing…";
        await wait(Math.min(500 + line.length * 28, 1300));
        typing.remove();
        status.textContent = "online";
        bubble("theirs", line);
      }
    });
    return this.turn;
  },

  /** What Sam says to `item`: its own answers the first time, then whatever comes to mind. */
  linesFor(item) {
    const count = said.get(item.title) ?? 0;
    said.set(item.title, count + 1);
    if (count === 0 && item.says?.length) return item.says;
    if (count === 1) return ["You sent me this one already."];
    return [any[sent++ % any.length]];
  },

  /** Lays the picture into the conversation, `carried` there by the hand or flying there by itself. */
  async receive(item, from, carried, atOnce = still) {
    const most = wide.matches ? { w: Math.min(200, log.clientWidth * 0.76), h: Math.min(150, Math.max(log.clientHeight - 156, 80)) } : { w: 190, h: Math.min(92, log.clientHeight - 44) };
    const k = Math.min(most.w / item.w, most.h / item.h, 1);
    const held = place(el("span", "held", item.node()), { display: "block", width: item.w * k, height: item.h * k });
    cover(held.firstChild, item.w, item.h, item.w * k, item.h * k);
    const node = bubble("mine picture waiting", held);
    node.classList.remove("new-in");
    node.dataset.thing = "image";
    log.scrollTop = log.scrollHeight;
    if (!atOnce) {
      const ghost = carried ?? ghostOf(item, from);
      const start = boxOf(ghost), end = boxOf(held);
      await tween(carried ? 200 : 420, (t) => setGhost(ghost, item, mix(start, end, t)), bezier(0.3, 0, 0.1, 1));
      ghost.remove();
    }
    node.classList.remove("waiting");
  },
};

function setGhost(ghost, item, r) {
  place(ghost, { left: r.x, top: r.y, width: r.w, height: r.h });
  cover(ghost.firstChild, item.w, item.h, r.w, r.h);
}
function ghostOf(item, r) {
  const ghost = el("div", "ghost", item.node());
  sky.append(ghost);
  setGhost(ghost, item, r);
  return ghost;
}

/* ---------- The shelf ---------- */

const shelf = new Shelf(shelfRoot, {
  strip: !wide.matches,
  on: {
    hide: () => {
      Object.assign(edge, { shut: true, pinned: false, until: { shelf: 0, chat: 0 } });
      edge.settle();
    },
    capture: () => freeze(),
    record: () => shelf.say("In the app, this starts a video."),
    more: () => shelf.say("In the app, settings are in here."),
    press: (item, cell, event) => carry(item, cell, event),
    send: (item) => send(item),
  },
});
for (const query of [wide, roomy]) {
  query.addEventListener("change", () => {
    shelf.strip = !wide.matches;
    shelf.render();
    edge.settle();
  });
}

const photo = (src, w, h) => () => place(Object.assign(el("img"), { src, alt: "" }), { width: w, height: h, "max-width": "none" });
// What was taken earlier: every lamp but the one Sam is waiting for.
for (const [title, src, ...says] of [
  ["Jean-Paul", "/assets/photos/croissant.webp", "Is it a real croissant?", "Don’t answer. Buy it."],
  ["Kevin", "/assets/photos/banana.webp", "No.", "Never show me this again."],
  ["Brenda", "/assets/photos/snail.webp", "Is delivery fast at least?"],
]) shelf.add(newItem({ origin: "snapario.com", icon: "home-page", when: "40 min", title, says, w: 400, h: 400, node: photo(src, 400, 400) }));

async function send(item, carried) {
  hurry();
  const from = boxOf(shelf.cell(item.id));
  const coming = edge.open("chat", 9000);
  edge.open("shelf", 9000);
  if (coming) await sleep(coming);
  item.used = item.justUsed = true;
  shelf.render();
  edge.settle();
  await chat.receive(item, from, carried);
  await chat.answer(chat.linesFor(item));
  edge.open("chat", wide.matches ? 3500 : 2600);
}

/** The picture leaves the shelf in the visitor's hand, and goes back when it is let go over nothing. */
function carry(item, cell, event) {
  if (event.button !== 0 || event.pointerType === "touch") return;
  event.preventDefault();
  const start = { x: event.clientX, y: event.clientY };
  const from = boxOf(cell);
  let ghost;
  const moved = (move) => {
    const p = { x: move.clientX, y: move.clientY };
    if (!ghost) {
      if (Math.hypot(p.x - start.x, p.y - start.y) < 5) return;
      cell.dataset.dragged = "yes";
      cell.classList.add("gone");
      ghost = ghostOf(item, from);
      edge.open("chat", 30000);
      edge.open("shelf", 30000);
    }
    const k = Math.min(1, 170 / Math.max(from.w, from.h));
    setGhost(ghost, item, { x: p.x - (start.x - from.x) * k, y: p.y - (start.y - from.y) * k, w: from.w * k, h: from.h * k });
    chatRoot.classList.toggle("over", inside(p, boxOf(chatRoot)));
    room.classList.add("wanted");
  };
  const ended = async (end) => {
    for (const [type, act] of [["pointermove", moved], ["pointerup", ended], ["pointercancel", ended]]) removeEventListener(type, act);
    chatRoot.classList.remove("over");
    room.classList.remove("wanted");
    if (!ghost) return;
    edge.until = { shelf: performance.now() + 5000, chat: performance.now() + 5000 };
    if (end.type === "pointerup" && inside({ x: end.clientX, y: end.clientY }, boxOf(chatRoot))) return send(item, ghost);
    if (end.type === "pointerup" && dark() && inside({ x: end.clientX, y: end.clientY }, boxOf(room))) return turnOn(item, ghost);
    const at = boxOf(ghost);
    await tween(260, (t) => setGhost(ghost, item, mix(at, from, t)), bezier(0.3, 0, 0.1, 1));
    ghost.remove();
    shelf.cell(item.id)?.classList.remove("gone");
    edge.settle();
  };
  addEventListener("pointermove", moved);
  addEventListener("pointerup", ended);
  addEventListener("pointercancel", ended);
}

/* ---------- Taking ---------- */

/** What a capture is called, and what Sam makes of it. */
function describe(rect, thing) {
  if (thing?.kind === "window") return { title: "Snapario", says: ["The whole page?", "Fine. I’ll read it."] };
  const node = thing?.node?.closest("[data-title]") ?? subjectOf(rect);
  const words = (thing?.kind === "text" || thing?.kind === "button") && thing.node.textContent.trim().replace(/\s+/g, " ");
  const says = (thing?.node?.closest("[data-says]") ?? node)?.dataset.says?.split("|");
  if (words && !node) return { title: words.slice(0, 46), says: thing.kind === "button" ? ["Do I press that?"] : undefined };
  return { title: node?.dataset.title ?? (words || "Screenshot").slice(0, 46), says };
}

let taken = 0;
let last; // The area taken last, for taking it again.
async function take(rect, thing, hand, { by = "visitor", about } = {}) {
  const item = newItem({ origin: "snapario.com", icon: "home-page", w: rect.w, h: rect.h, node: shotOf(rect), ...describe(rect, thing), ...about });
  const subject = still ? null : cutoutIn(rect);
  const lines = still || subject ? [] : linesIn(rect);
  if (by === "visitor") {
    taken++;
    last = rect;
  }
  edge.shut = false;
  if (still) {
    picker.close();
    shelf.add(item);
    edge.open("shelf", 9000);
    return item;
  }
  // The dark and the frame fade out under the picture that lifts off them.
  const veil = place(el("div", "picked"), { translate: `${rect.x}px ${rect.y}px`, width: rect.w, height: rect.h });
  sky.append(veil);
  veil.animate([{ opacity: picker.on ? 1 : 0.5 }, { opacity: 0 }], { duration: 320, fill: "forwards" }).finished.then(() => veil.remove());
  picker.close();
  // On a narrow screen an empty shelf only comes up with its first picture.
  if (!wide.matches && !shelf.items.length) edge.pinned = true;
  const there = sleep(edge.open("shelf", 9000));
  await fly(sky, item, rect, {
    hand, subject, lines,
    land: async () => {
      await there;
      item.arriving = true;
      shelf.add(item);
      $(".shelf-list, .cells", shelfRoot).scrollTo(0, 0);
      return shelf.cell(item.id);
    },
  });
  item.arriving = edge.pinned = false;
  shelf.render();
  edge.settle();
  return item;
}

const picker = new Picker($("[data-freeze]"), { take: (rect, thing, hand) => take(rect, thing, hand) });
function freeze() {
  hurry();
  document.body.classList.add("used-keys");
  picker.open({ from: { x: innerWidth / 2, y: innerHeight / 2 } });
}
for (const button of $$("[data-freeze-now]")) button.addEventListener("click", freeze);
// The real keys, where the browser lets a page have them.
addEventListener("keydown", (event) => {
  const { code, metaKey, ctrlKey, shiftKey, altKey } = event;
  if (code !== "Digit3" || altKey || !(windows() ? ctrlKey && shiftKey : metaKey && !shiftKey)) return;
  event.preventDefault();
  freeze();
});

const flipShelf = () => {
  const open = !shelfRoot.classList.contains("away");
  Object.assign(edge, { pinned: !open, shut: open, until: { shelf: 0, chat: 0 } });
  edge.settle();
};
const screen = () => ({ x: 0, y: 0, w: innerWidth, h: innerHeight });
const run = {
  area: freeze,
  screen: (hand) => take(screen(), { kind: "window" }, hand),
  again: (hand) => (last ? take(last, null, hand) : freeze()),
  shelf: flipShelf,
};
for (const button of $$("[data-run]")) {
  button.addEventListener("click", (event) => run[button.dataset.run](event.detail ? { x: event.clientX, y: event.clientY } : middle(boxOf(button))));
}

// A lamp and a sentence can also be taken with a click, without the keys.
for (const node of $$(".lamp, [data-take]")) {
  node.addEventListener("click", (event) => {
    hurry();
    const kind = node.dataset.thing;
    const rect = rectOf(node, kind);
    take(rect, { kind, node }, event.detail ? { x: event.clientX, y: event.clientY } : middle(rect));
  });
}

/* ---------- The menu bar icon ---------- */

shelfLink.hidden = false;
shelfLink.addEventListener("click", flipShelf);

/* ---------- Once, by itself ---------- */

// The visitor does anything at all, and the rest of it is simply there.
let hurry = () => {};
const hurried = new Promise((done) => {
  hurry = () => {
    hurry.done = true;
    done();
  };
});
const rest = (ms) => (hurry.done || still ? Promise.resolve() : Promise.race([sleep(ms), hurried]));

async function show() {
  const her = $("[data-her]");
  // Where she stands in the frame round her, in the wide photo and in the tall one.
  Object.assign(her.dataset, matchMedia("(max-width: 720px)").matches
    ? { cut: "/assets/photos/her-tall-cut.webp", at: ".209 .086 .746 .93" }
    : { cut: "/assets/photos/her-cut.webp", at: ".052 .055 .738 .925" });
  const pointer = el("div", "pointer", icon("pointer"));
  const keycast = el("div", "keycast");
  sky.append(pointer, keycast);
  let at = { x: innerWidth * 0.44, y: innerHeight * 0.92 };
  const to = async (p, ms) => {
    const from = at;
    const until = performance.now() + ms;
    await tween(hurry.done ? 1 : ms, (t) => {
      if (hurry.done && performance.now() < until) return;
      at = mix(from, p, t);
      place(pointer, { translate: `${at.x}px ${at.y}px` });
    }, bezier(0.4, 0, 0.15, 1));
    at = p;
  };
  const press = async () => {
    pointer.classList.add("down");
    await rest(130);
    pointer.classList.remove("down");
  };
  const mouse = wide.matches && !touch;

  // There is nothing to take before the photo is there.
  await $(".hero-pic img").decode().catch(() => {});
  await rest(1000);
  if (!hurry.done) {
    if (mouse) pointer.classList.add("on");
    keycast.append(...(windows() ? ["Ctrl", "Shift", "3"] : ["⌘", "3"]).map((cap) => el("kbd", "", cap)));
    if (!mouse) keycast.replaceChildren();
    await to(at, 1);
    await rest(420);
    picker.open({ show: true, from: at });
  }
  const aimAt = () => { const box = boxOf(her); return { x: box.x + box.w * 0.6, y: box.y + box.h * 0.45 }; };
  // On a narrower screen the chat stands closer: none of it belongs in the picture.
  const frame = (whole) => {
    const box = boxOf(her);
    // In a small window the words reach her: the picture starts after them.
    const words = $$(".hero .actions a").map(boxOf).filter((r) => r.w && r.y + r.h > box.y);
    const x = Math.max(box.x, 0, ...words.map((r) => r.x + r.w + 4));
    return { x, y: box.y, w: Math.min(box.x + box.w, wide.matches ? chatRoot.offsetLeft - 8 : innerWidth) - x, h: whole ? box.h : Math.min(box.y + box.h, innerHeight) - box.y };
  };
  const target = aimAt();
  if (!hurry.done) {
    keycast.classList.add("out");
    // On its way the pointer crosses the headline's edge of the wall, then finds her.
    await to(target, mouse ? 760 : 300);
  }
  let item;
  const about = { title: "Looking for it", says: [] };
  if (!hurry.done) {
    picker.levels = levelsAt(target);
    picker.light({ rect: frame(), kind: "image", node: her });
    await rest(820);
  }
  if (!hurry.done) {
    await press();
    item = await take(frame(), null, target, { by: "show", about });
  } else {
    picker.close();
    const rect = frame(true);
    item = newItem({ origin: "snapario.com", icon: "home-page", w: rect.w, h: rect.h, node: shotOf(rect), ...about });
    shelf.add(item);
    edge.settle();
  }
  await rest(260);

  // From the shelf into the chat, in one move.
  let ghost;
  const cell = shelf.cell(item.id);
  if (!hurry.done && mouse) {
    const from = boxOf(cell);
    await to(middle(from), 500);
    await rest(120);
    pointer.classList.add("down");
    cell.classList.add("gone");
    ghost = ghostOf(item, from);
    const drop = boxOf(chatRoot);
    chatRoot.classList.add("over");
    const goal = { x: drop.x + drop.w * 0.58, y: drop.y + drop.h * 0.55 };
    const k = Math.min(1, 170 / Math.max(from.w, from.h));
    const size = { w: from.w, h: from.h };
    const carried = to(goal, 680);
    await tween(680, (t) => {
      const s = 1 + (k - 1) * Math.min(t * 3, 1);
      setGhost(ghost, item, { x: at.x - (size.w * s) / 2, y: at.y - (size.h * s) / 2, w: size.w * s, h: size.h * s });
    }, (t) => t);
    await carried;
    pointer.classList.remove("down");
    chatRoot.classList.remove("over");
  } else if (!hurry.done) await sleep(edge.open("chat", 9000));
  item.used = item.justUsed = true;
  shelf.render();
  edge.settle();
  if (hurry.done) ghost?.remove();
  await chat.receive(item, boxOf(shelf.cell(item.id)), ghost, hurry.done || still);
  await rest(260);
  bubble("mine", "Me, looking for the screenshot.");
  setTimeout(() => pointer.classList.remove("on"), 500);
  await chat.answer(["Take your time."], rest);
  if (!wide.matches && !hurry.done) edge.until.chat = performance.now() + 1800;
  edge.settle();
  pointer.remove();
  keycast.remove();
}

for (const root of [shelfRoot, chatRoot]) root.hidden = false;
edge.look();
addEventListener("resize", () => edge.look());
for (const type of ["pointerdown", "keydown"]) addEventListener(type, () => hurry(), { capture: true });
addEventListener("scroll", () => scrollY > 80 && hurry(), { passive: true });
if (scrollY > 80 || still) hurry();
const showing = show();

/* ---------- The end: the room is dark until the goose is put on its table ---------- */

const end = $("[data-end]");
const room = $("[data-room]");
const standing = $("[data-standing]");
const found = $("[data-found]");
const dark = () => end.classList.contains("unlit") && !turning;
let turning = false;

/** The goose from the shelf. For somebody who never took it, it is there all the same. */
function gooseOnShelf() {
  const taken = shelf.items.find((item) => item.title === "Gerald");
  if (taken) return taken;
  const item = newItem({
    origin: "snapario.com", icon: "home-page", title: "Gerald", w: 400, h: 400, says: ["That is a goose.", "How much is the goose?"],
    node: photo("/assets/photos/goose.webp", 400, 400),
  });
  shelf.add(item);
  return item;
}

async function turnOn(item, ghost) {
  if (!dark()) return ghost?.remove();
  turning = true;
  const cell = shelf.cell(item.id);
  const from = boxOf(ghost ?? cell), to = boxOf(standing);
  ghost?.remove();
  cell?.classList.remove("gone");
  // It steps out of its picture, crosses the room and stands on the table.
  const a = middle(from), b = middle(to), k = Math.min((from.h * 0.67) / to.h, 1.4);
  const x = a.x - b.x, y = a.y - b.y;
  standing.classList.add("here");
  const off = "brightness(0.4) saturate(0.7)", warm = "sepia(0.3) saturate(1.7) brightness(1.04)";
  await standing.animate([
    { translate: `${x}px ${y}px`, scale: k, filter: "none" },
    { translate: `${x * 0.45}px ${Math.min(y, 0) * 0.5 - 60}px`, scale: (k + 1) / 2, filter: "brightness(0.7)", offset: 0.55 },
    { translate: "0 0", scale: 1, filter: off },
  ], { duration: 900, easing: "cubic-bezier(0.45, 0, 0.3, 1)", fill: "forwards" }).finished;
  await sleep(420);
  end.classList.add("lit");
  standing.animate([off, "brightness(1.25)", "brightness(0.55)", "brightness(1.15)", "brightness(0.8)", warm].map((filter) => ({ filter })), { duration: 520, fill: "forwards" });
  found.textContent = taken ? "There it is, right where you left it." : "There it is. From now on, it always is.";
  await sleep(480);
  if (wide.matches) chat.answer(["OK. I want the goose."]);
  standing.classList.add("done");
  await sleep(1900);
  end.classList.remove("unlit", "lit");
  standing.classList.remove("here", "done");
  // On a phone the strip has done its part, and the way to the computer is under it.
  if (wide.matches) return;
  edge.shut = true;
  edge.settle();
}

if (!still) {
  end.classList.add("unlit");
  const lit = found.textContent;
  found.textContent = "It’s dark. Where’s the goose?";
  once(end, async () => {
    await showing;
    const item = gooseOnShelf();
    edge.shut = false;
    edge.settle();
    await sleep(wide.matches ? 2600 : 1700);
    // Not while the visitor is carrying it there.
    while ($(".ghost", sky)) await sleep(200);
    await turnOn(item).catch(() => {
      end.classList.remove("unlit");
      found.textContent = lit;
    });
  }, 0.4);
}

/** Done in the editor: it steps aside, and the picture waits next to the chat it is for. */
let asked = false;
async function done(rect, hand) {
  const landing = take(rect, null, hand, { about: { title: "Gerald, with notes", says: ["You circled it again.", "I do like the feet."] } });
  if (!wide.matches) return;
  edge.beside = true;
  edge.open("shelf", 14000);
  edge.open("chat", 14000);
  const item = await landing;
  if (!asked) chat.answer(["Well? Show me."]);
  asked = true;
  shelf.cell(item.id)?.classList.add("nudge");
}

startEditor({ done, hurry });
startVanish();
