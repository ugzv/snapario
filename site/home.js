// The page as a screen: one shelf and one chat at its edge, and anything on it can be taken,
// kept and dropped. It shows that once by itself, then the visitor does it.
import { $, $$, el, icon, place, still, cover, newItem, Shelf } from "./shelf.js";
import { boxOf, middle, mix, inside, sleep, tween, bezier, fly } from "./flight.js";
import { Picker, levelsAt, subjectOf, shotOf, cutoutIn, linesIn } from "./capture.js";
import { once } from "./page.js";
import { startEditor } from "./editor.js";

const sky = $("[data-sky]");
const shelfRoot = $("[data-shelf]");
const chatRoot = $("[data-chat]");
const shelfLink = $("[data-shelf-link]");
const wide = matchMedia("(min-width: 1081px)");
const windows = () => /^(x64|arm64)$/.test(document.body.dataset.device ?? "");

/* ---------- The edge of the screen: open where the page talks about it, or when something lands ---------- */

const edge = {
  sections: new Set(), // The sections in view that want it open.
  until: { shelf: 0, chat: 0 },
  shut: false, // The visitor closed it, so it stays closed until they take something.
  pinned: false,

  settle() {
    const now = performance.now();
    const here = this.sections.size > 0 && !this.shut;
    const shelfOpen = this.pinned || here || now < this.until.shelf;
    const chatOpen = (here && wide.matches) || now < this.until.chat;
    shelfRoot.classList.toggle("away", !shelfOpen || (!wide.matches && !shelf.items.length && !this.pinned));
    chatRoot.classList.toggle("away", !chatOpen);
    shelfLink.setAttribute("aria-expanded", String(!shelfRoot.classList.contains("away")));
    shelfLink.classList.toggle("waiting", shelf.items.some((item) => !item.used));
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
};

const seen = new IntersectionObserver((entries) => {
  for (const { target, isIntersecting } of entries) edge.sections[isIntersecting ? "add" : "delete"](target);
  // Leaving a section that is about it, it goes too.
  if (!edge.sections.size) Object.assign(edge, { shut: false, until: { shelf: 0, chat: 0 } });
  edge.settle();
}, { rootMargin: "-30% 0px -30% 0px" });

// On a narrow screen the chat stands in front of the page, so reading on puts it away.
let readAt = 0;
addEventListener("scroll", () => {
  if (wide.matches || !edge.until.chat || Math.abs(scrollY - readAt) < 120) return;
  readAt = scrollY;
  edge.until.chat = 0;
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
    const most = { w: Math.min(214, chatRoot.clientWidth * 0.7), h: 168 };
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
    more: () => shelf.say("In the app, settings are in here."),
    press: (item, cell, event) => carry(item, cell, event),
    send: (item) => send(item),
  },
});
wide.addEventListener("change", () => {
  shelf.strip = !wide.matches;
  shelf.render();
  edge.settle();
});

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
  };
  const ended = async (end) => {
    for (const [type, act] of [["pointermove", moved], ["pointerup", ended], ["pointercancel", ended]]) removeEventListener(type, act);
    chatRoot.classList.remove("over");
    if (!ghost) return;
    edge.until = { shelf: performance.now() + 5000, chat: performance.now() + 5000 };
    if (end.type === "pointerup" && inside({ x: end.clientX, y: end.clientY }, boxOf(chatRoot))) return send(item, ghost);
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
async function take(rect, thing, hand, { by = "visitor", about } = {}) {
  const item = newItem({ origin: "snapario.com", icon: "home-page", w: rect.w, h: rect.h, node: shotOf(rect), ...describe(rect, thing), ...about });
  const subject = still ? null : cutoutIn(rect);
  const lines = still || subject ? [] : linesIn(rect);
  if (by === "visitor") {
    taken++;
    document.body.dispatchEvent(new CustomEvent("taken", { detail: taken }));
  }
  edge.shut = false;
  if (still) {
    picker.close();
    shelf.add(item);
    edge.open("shelf", 9000);
    return item;
  }
  // The dark and the frame fade out under the picture that lifts off them.
  const veil = place(el("div", "picked"), { left: rect.x, top: rect.y, width: rect.w, height: rect.h });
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
  picker.open({ from: { x: innerWidth / 2, y: innerHeight / 2 } });
}
for (const button of $$("[data-freeze-now]")) button.addEventListener("click", freeze);

// A lamp can also be taken with a click, without the keys.
for (const lamp of $$(".lamp")) {
  lamp.addEventListener("click", (event) => {
    hurry();
    const photo = boxOf(lamp);
    const rect = { x: photo.x, y: Math.max(photo.y, 0), w: photo.w, h: Math.min(photo.y + photo.h, innerHeight) - Math.max(photo.y, 0) };
    const hand = event.detail ? { x: event.clientX, y: event.clientY } : middle(rect);
    take(rect, { kind: "image", node: lamp }, hand);
  });
}

/* ---------- The menu bar icon ---------- */

shelfLink.hidden = false;
shelfLink.addEventListener("click", () => {
  const open = !shelfRoot.classList.contains("away");
  Object.assign(edge, { pinned: !open, shut: open, until: { shelf: 0, chat: 0 } });
  edge.settle();
});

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
    : { cut: "/assets/photos/her-cut.webp", at: ".052 .095 .738 .928" });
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
  const mouse = wide.matches;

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
  const box = boxOf(her);
  const target = { x: box.x + box.w * 0.6, y: box.y + box.h * 0.45 };
  if (!hurry.done) {
    keycast.classList.add("out");
    // On its way the pointer crosses the headline's edge of the wall, then finds her.
    await to(target, mouse ? 760 : 300);
  }
  let item;
  // On a narrower screen the chat stands closer: none of it belongs in the picture.
  const end = Math.min(box.x + box.w, mouse ? boxOf(chatRoot).x - 8 : innerWidth);
  const rect = { x: Math.max(box.x, 0), y: box.y, w: end - Math.max(box.x, 0), h: Math.min(box.y + box.h, innerHeight) - box.y };
  const about = { title: "Looking for it", says: [] };
  if (!hurry.done) {
    picker.levels = levelsAt(target);
    picker.light({ rect, kind: "image", node: her });
    await rest(820);
  }
  if (!hurry.done) {
    await press();
    item = await take(rect, null, target, { by: "show", about });
  } else {
    picker.close();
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
    const grip = middle(from), drop = boxOf(chatRoot);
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
  bubble("mine", "Me, looking for that screenshot.");
  setTimeout(() => pointer.classList.remove("on"), 500);
  await chat.answer(["Which one?"], rest);
  await rest(700);
  bubble("mine", "The goose.");
  await chat.answer(["The what"], rest);
  if (!mouse && !hurry.done) edge.until.chat = performance.now() + 1800;
  edge.settle();
  pointer.remove();
  keycast.remove();
}

for (const root of [shelfRoot, chatRoot]) root.hidden = false;
for (const section of $$("[data-dock]")) seen.observe(section);
for (const type of ["pointerdown", "keydown"]) addEventListener(type, () => hurry(), { capture: true });
addEventListener("scroll", () => scrollY > 80 && hurry(), { passive: true });
if (scrollY > 80 || still) hurry();
const showing = show();

/* ---------- The end: the same question ---------- */

once($("[data-end]"), async () => {
  await showing;
  const count = shelf.items.length;
  const line = $("[data-found]");
  if (taken) line.textContent = `There it is. ${count === 1 ? "The one you took" : `All ${count} of them`}, right where you left ${count === 1 ? "it" : "them"}.`;
  edge.shut = false;
  edge.settle();
}, 0.4);

startEditor({ take, hurry });
