// The made-up Mac under the headline. It plays one capture from a travel video into a Slack
// channel, and hands over to the visitor the moment they touch it: whatever is under the pointer
// lights up, a click takes it, and the same goes for marking it and typing a note.
import { $, $$, el, icon, place, still, cover, markNodes, Shelf, sampleShelf, newItem } from "./shelf.js";

const mac = $("[data-mac]");
const screen = $(".screen", mac);
const scene = $(".scene", screen);
const browser = $(".browser", scene);
const frame = $("[data-frame]", scene);
const spot = $("[data-spot]", scene);
const slack = $("[data-slack]", scene);
const composer = $(".composer", slack);
const log = $("[data-log]", slack);
const attach = $("[data-attach]", slack);
const typed = $("[data-typed]", slack);
const placeholder = $("[data-placeholder]", slack);
const post = $("[data-post]", slack);
const freeze = $("[data-freeze]");
const picked = $("[data-picked]");
const marksLayer = $("[data-marks]");
const sizeBadge = $("[data-size]");
const hoverBox = $("[data-hover]");
const noteInput = el("input");
noteInput.type = "text";
noteInput.maxLength = 40;
noteInput.placeholder = "Add a note";
noteInput.autocomplete = "off";
noteInput.spellcheck = false;
noteInput.setAttribute("aria-label", "Note for the mark");
const noteField = el("label", "mark-input", noteInput);
noteField.hidden = true;
freeze.append(noteField);
const pickBar = $('[data-bar="pick"]');
const manyBar = $('[data-bar="many"]');
const markBar = $('[data-bar="mark"]');
const flight = $("[data-flight]");
const keycast = $("[data-keycast]");
const pointer = $("[data-pointer]");
const shelfRoot = $("[data-shelf]");
const hint = $("[data-hint]");
const playButton = $("[data-play]");
const replayButton = $("[data-replay]");
const chapters = $$("[data-chapters] li");
const firstMessages = [...log.children];

/* ---------- Places, in the screen's own pixels ---------- */

const size = () => ({ w: screen.offsetWidth, h: screen.offsetHeight });
const scale = () => screen.getBoundingClientRect().width / screen.offsetWidth;
function rectOf(node) {
  const base = screen.getBoundingClientRect();
  const r = node.getBoundingClientRect();
  const k = scale();
  return { x: (r.left - base.left) / k, y: (r.top - base.top) / k, w: r.width / k, h: r.height / k };
}
function pointOf(event) {
  const base = screen.getBoundingClientRect();
  const k = scale();
  const { w, h } = size();
  return {
    x: Math.min(Math.max((event.clientX - base.left) / k, 0), w),
    y: Math.min(Math.max((event.clientY - base.top) / k, 0), h),
  };
}
const span = (a, b) => ({ x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(a.x - b.x), h: Math.abs(a.y - b.y) });
const inside = (p, r) => p.x >= r.x && p.x <= r.x + r.w && p.y >= r.y && p.y <= r.y + r.h;
const middle = (r) => ({ x: r.x + r.w / 2, y: r.y + r.h / 2 });
const grow = (r, by) => ({ x: r.x - by, y: r.y - by, w: r.w + by * 2, h: r.h + by * 2 });
const area = (r) => r.w * r.h;
const contains = (outer, r) => r.x >= outer.x - 3 && r.y >= outer.y - 3 && r.x + r.w <= outer.x + outer.w + 3 && r.y + r.h <= outer.y + outer.h + 3;
const overlap = (a, b) =>
  Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x)) *
  Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y));
const mix = (a, b, t) => Object.fromEntries(Object.keys(b).map((key) => [key, a[key] + (b[key] - a[key]) * t]));

/* ---------- Time ---------- */

const Stopped = Symbol("stopped");
let run = 0; // The show that is playing; a new number ends the old one.
let epoch = 0; // Counts resets, so a flight in the air does not land on a fresh shelf.
const alive = (token) => {
  if (token !== run) throw Stopped;
};
const sleep = (ms) => new Promise((done) => setTimeout(done, ms));
async function wait(ms, token) {
  await sleep(ms);
  alive(token);
}

function bezier(x1, y1, x2, y2) {
  const sample = (a, b, t) => ((1 - 3 * b + 3 * a) * t + (3 * b - 6 * a)) * t * t + 3 * a * t;
  return (x) => {
    let low = 0;
    let high = 1;
    let t = x;
    for (let i = 0; i < 24; i++) {
      const v = sample(x1, x2, t);
      if (v < x) low = t;
      else high = t;
      t = (low + high) / 2;
    }
    return sample(y1, y2, t);
  };
}
const gentle = bezier(0.42, 0, 0.58, 1);
const carried = bezier(0.45, 0, 0.2, 1); // The app's own flight curve.
const spring = (t) => (t === 1 ? 1 : 1 - Math.exp(-6.5 * t) * Math.cos(8 * t));

/** Calls `step` with 0 to 1 over `ms`. Ends early when `token` names a show that has stopped. */
function tween(ms, step, { token, ease = gentle } = {}) {
  return new Promise((done) => {
    const start = performance.now();
    const frame = (now) => {
      if (token !== undefined && token !== run) return done();
      const t = Math.min(Math.max((now - start) / ms, 0), 1);
      step(t === 1 ? 1 : ease(t));
      if (t < 1) requestAnimationFrame(frame);
      else done();
    };
    requestAnimationFrame(frame);
  });
}

/* ---------- Pointer, keys and words ---------- */

let at = { x: 0, y: 0 };
function pointerTo(p) {
  at = p;
  place(pointer, { translate: `${p.x}px ${p.y}px` });
}
function showPointer(on, crosshair = false) {
  pointer.classList.toggle("on", on);
  pointer.classList.toggle("crosshair", crosshair);
}
function glide(to, ms, token) {
  const from = at;
  return tween(ms, (t) => pointerTo(mix(from, to, t)), { token }).then(() => alive(token));
}
let keyTimer;
function keys(...caps) {
  keycast.replaceChildren(...caps.map((cap) => el("kbd", "", cap)));
  clearTimeout(keyTimer);
  keyTimer = setTimeout(() => keycast.replaceChildren(), 1100);
}
function say(text) {
  if (hint.textContent === text) return;
  hint.textContent = text;
  if (!still) hint.animate([{ opacity: 0, translate: "0 5px" }, { opacity: 1, translate: "0 0" }], { duration: 280, easing: "ease-out" });
}

/** Fills the track under the Mac up to `at`: over the time the show spends there, or at once for the visitor. */
function chapter(at, ms = 0) {
  chapters.forEach((node, i) => {
    node.classList.toggle("done", i < at);
    node.classList.toggle("on", i === at);
  });
  if (at >= 0) place(chapters[at], { "--ms": `${playing ? ms : 400}ms` });
}

/* ---------- The shelf ---------- */

const shelf = new Shelf(shelfRoot, {
  ...sampleShelf(),
  on: {
    capture: () => {
      takeOver();
      startPicking();
    },
    record: () => {
      takeOver();
      showRecording();
    },
    more: () => shelf.say("In the app, this opens capture controls and settings."),
    hide: () => {
      takeOver();
      shelfRoot.classList.add("away");
      say("Use the Snapario icon in the menu bar to reopen the shelf.");
    },
    press: (item, cell, event) => press(item, cell, event),
    send: (item) => {
      takeOver();
      send(item);
    },
    notes: (item) => {
      takeOver();
      startPicking();
      startMarking(item.area);
      picking.edit = item;
    },
    again: (item) => {
      takeOver();
      take(item.area);
    },
  },
});

const showRecording = () => $("#record").scrollIntoView({ block: "center" });

/* ---------- Taking a picture ---------- */

/** A drawing of what is on screen now inside `rect`, made again for every place that shows it. */
function shotOf(rect, marks) {
  const frozen = scene.cloneNode(true);
  const { w, h } = size();
  return () => {
    const copy = place(frozen.cloneNode(true), { width: w, height: h, transform: `translate(${-rect.x}px, ${-rect.y}px)` });
    return place(el("div", "shot", copy, ...markNodes(marks, rect, marks.length > 1)), { width: rect.w, height: rect.h });
  };
}

/** What a capture of `rect` would be told apart by: where it came from and what is in it. */
function describe(rect) {
  const holds = (node) => {
    const r = rectOf(node);
    return overlap(rect, r) > 0.6 * r.w * r.h;
  };
  const mostlyIn = (node) => overlap(rect, rectOf(node)) > 0.5 * rect.w * rect.h;
  const about = { spot: holds(spot), frame: holds(frame), video: mostlyIn(browser), chat: mostlyIn(slack) };
  const when = "21:02";
  if (about.video)
    return { ...about, origin: "youtube.com", icon: "yt", strip: ["48 hours in Lisbon - YouTube", "youtube.com/watch", "Safari · " + when] };
  if (about.chat) return { ...about, origin: "Slack", icon: "slack", strip: ["# may-trip - Flatmates", "", "Slack · " + when] };
  return { ...about, origin: "Desktop", icon: "desk", strip: ["Screenshot", "", when] };
}

/** The picture of `rect`, and what it shows on its way, both read off the page before the freeze goes. */
function capture(rect, marks = []) {
  const about = describe(rect);
  const beat = still ? null : beatOf(rect);
  const item = newItem({
    w: rect.w, h: rect.h, node: shotOf(rect, marks), area: rect, marks: marks.length, kind: "capture",
    about, icon: about.icon, strip: about.strip, title: about.strip[0], label: "Your capture from " + about.origin,
  });
  return { item, rect, about, beat };
}

const take = (rect, marks) => land([capture(rect, marks)]).then(([item]) => item);

/** Lets the screen go and brings what was captured to the shelf, one after another. */
async function land(shots) {
  const { rect } = shots[0];
  const batch = shots.length > 1 ? {} : undefined; // What was picked together stays together.
  const flown = epoch;
  const veil = still ? null : picked.cloneNode();
  endPicking();
  if (veil) {
    // The dark and the frame fade out under the picture that lifts off them.
    place(veil, { left: rect.x, top: rect.y, width: rect.w, height: rect.h }).classList.add("on", "fit");
    flight.append(veil);
    veil.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 300, fill: "forwards" }).finished.then(() => veil.remove());
  }
  chapter(2, 2100);
  let shelfComing = shelfRoot.classList.contains("away");
  shelfRoot.classList.remove("away");
  const visitor = !playing;
  for (const shot of shots) {
    if (flown !== epoch) break;
    if (still) shelf.add(shot.item, shot.about.origin, shot.about.icon, batch);
    else await fly(shot, shelfComing, visitor ? calmNext() : "full", batch);
    shelfComing = false;
  }
  const one = batch ? "a" : "the";
  if (visitor) say(lastPointer === "touch" ? `Tap ${one} screenshot on the shelf to send it to Slack.` : `Drag ${one} screenshot into Slack or click it to send.`);
  return shots.map((shot) => shot.item);
}

/* ---------- The flight ---------- */

// As the app's Flight: one beat for what was found, a weight for the size, and less of the
// show for captures that come one after another.

/** Where the tram is in the video's photo, as shares of it. Cut out of it as the app would. */
const subjectShare = { x: 264 / 1280, y: 265 / 720, w: 410 / 1280, h: 384 / 720 };
let subjectPicture = null;
function loadSubject() {
  if (still || subjectPicture) return;
  subjectPicture = new Image();
  subjectPicture.src = "/assets/photos/tram-subject.webp";
}

/** The lines of writing inside `rect`, in reading order: top to bottom, then left to right. */
function linesIn(rect) {
  const lines = [];
  const range = document.createRange();
  const walk = document.createTreeWalker(scene, NodeFilter.SHOW_TEXT);
  for (let node; (node = walk.nextNode()); ) {
    if (!node.data.trim() || node.parentElement.checkVisibility?.({ opacityProperty: true, visibilityProperty: true }) === false) continue;
    range.selectNodeContents(node);
    const base = screen.getBoundingClientRect();
    const k = scale();
    for (const r of range.getClientRects()) {
      const line = { x: (r.left - base.left) / k, y: (r.top - base.top) / k, w: r.width / k, h: r.height / k };
      if (line.w < 2 || !contains(rect, line)) continue;
      // The words of one line are one line, not each their own: closer than a line is tall.
      const before = lines.find((other) => Math.abs(middle(other).y - middle(line).y) < Math.min(other.h, line.h) / 2 && Math.abs(line.x - other.x - other.w) < Math.min(other.h, line.h));
      if (before) Object.assign(before, span({ x: before.x, y: Math.min(before.y, line.y) }, { x: line.x + line.w, y: Math.max(before.y + before.h, line.y + line.h) }));
      else lines.push(line);
    }
  }
  const rows = [];
  for (const line of lines.sort((a, b) => a.y - b.y)) {
    const row = rows.at(-1);
    if (row?.some((other) => Math.abs(middle(other).y - middle(line).y) < Math.min(other.h, line.h) / 2)) row.push(line);
    else rows.push([line]);
  }
  return rows.flatMap((row) => row.sort((a, b) => a.x - b.x));
}

/** The one thing shown on the way, the first that fits: a photo's subject, the lines read, or the ring. */
function beatOf(rect) {
  const photo = rectOf($("img", frame));
  const subject = {
    x: photo.x + subjectShare.x * photo.w, y: photo.y + subjectShare.y * photo.h,
    w: subjectShare.w * photo.w, h: subjectShare.h * photo.h,
  };
  // A photo takes at least half of it, and its subject is in it, neither a speck nor all of it.
  const share = overlap(rect, subject) / area(rect);
  if (subjectPicture?.complete && subjectPicture.naturalWidth && overlap(rect, photo) >= area(rect) * 0.5
    && overlap(rect, subject) >= area(subject) * 0.5 && share >= 0.04 && share <= 0.8) return { beat: "subject", subject };
  const lines = linesIn(rect);
  if (lines.length >= 2) return { beat: "reading", lines: lines.slice(0, 24) };
  return { beat: "ring" };
}

/** A button hops, a window glides. */
function weightOf(rect) {
  const { w, h } = size();
  if (area(rect) <= 160 * 160) return "light";
  return area(rect) >= w * h * 0.4 ? "heavy" : "normal";
}

/** Captures this close together are one run: the first gets the whole flight, the next less, the rest least. */
const pace = { last: -Infinity, run: 0 };
function calmNext() {
  const now = performance.now();
  pace.run = now - pace.last < 20000 ? pace.run + 1 : 1;
  pace.last = now;
  return pace.run === 1 ? "full" : pace.run === 2 ? "short" : "slide";
}

/** Milliseconds from lift-off to the cell, never longer than before beats. */
function glideTime(distance, weight, calm) {
  const ms = calm === "slide" ? 260 + distance / 20 : calm === "short" ? 340 + distance / 14
    : weight === "light" ? 320 + distance / 12 : weight === "heavy" ? 520 + distance / 9 : 420 + distance / 10;
  return Math.min(ms, calm === "full" ? 650 : 450);
}
function riseOf(distance, weight, calm) {
  const full = Math.min(150, distance * 0.3);
  if (calm !== "full") return calm === "short" ? full * 0.35 : 0;
  return full * { light: 0.8, normal: 1, heavy: 0.6 }[weight];
}
const springs = {
  light: (t) => (t === 1 ? 1 : 1 - Math.exp(-5 * t) * Math.cos(9.5 * t)),
  normal: spring,
  heavy: (t) => (t === 1 ? 1 : 1 - Math.exp(-8 * t) * Math.cos(5 * t)),
};
const straight = bezier(0.3, 0, 0.2, 1);
const weighty = bezier(0.55, 0, 0.2, 1);

/** The app's flight: off the page, over in an arc, and set down into its cell. */
async function fly({ item, rect, about, beat: { beat, lines, subject } }, shelfComing, calm, batch) {
  const flown = epoch;
  const weight = weightOf(rect);
  const face = item.node();
  const card = el("div", "card-fly", face);
  // What the beat puts on the picture rides along with it, and is gone as it lands.
  const riders = [];
  const held = calm === "full";
  if (held && beat === "ring") {
    // Light runs over it from the corner the pointer is at, as in the app.
    const right = at.x > rect.x + rect.w / 2, low = at.y > rect.y + rect.h / 2;
    const light = el("i", "shine");
    light.style.setProperty("--way", `to ${low ? "bottom" : "top"} ${right ? "right" : "left"}`);
    card.append(light);
    const off = `${right ? 0 : 100}% ${low ? 0 : 100}%`, on = `${right ? 100 : 0}% ${low ? 100 : 0}%`;
    light.animate([{ backgroundPosition: off }, { backgroundPosition: on }], { duration: 460, easing: "cubic-bezier(0.3, 0.1, 0.4, 1)", fill: "forwards" }).finished.then(() => light.remove());
  }
  // A ring of colour turns round it while it is held up, and lets go as it leaves.
  const ring = el("i", "aura");
  // A photo's subject, off the card so it can step beyond its edge.
  const lifted = el("div", "subject-lift");
  const stand = el("div", "subject-stand");
  lifted.append(stand);
  flight.append(ring, card, lifted);
  const look = (l) => {
    const transform = `rotate(${l.lean || 0}rad) scale(${l.sx ?? 1}, ${l.sy ?? 1})`;
    place(card, {
      left: l.x, top: l.y, width: l.w, height: l.h, "border-radius": l.corner,
      "box-shadow": `0 0 0 ${l.edge}px #fff, 0 ${l.drop}px ${l.blur}px rgb(${255 * l.glow} ${84 * l.glow} ${36 * l.glow} / ${l.shade})`,
      transform,
    });
    place(ring, { left: l.x - 5, top: l.y - 5, width: l.w + 10, height: l.h + 10, "border-radius": l.corner + 5, opacity: l.ring, transform });
    place(lifted, { left: l.x, top: l.y, width: l.w, height: l.h, transform });
    cover(face, rect.w, rect.h, l.w, l.h);
    cover(stand, rect.w, rect.h, l.w, l.h);
  };

  // A small thing pops up a little larger, a window comes off much smaller, lower and heavier.
  const flat = { ...rect, corner: 0, edge: 0, drop: 0, blur: 0, shade: 0, glow: 1, ring: 0 };
  const shrink = weight === "light" ? 1.08 : Math.min(0.9, 560 / Math.max(rect.w, rect.h));
  const w = rect.w * shrink;
  const h = rect.h * shrink;
  const corner = Math.min(12, Math.min(w, h) / 6);
  const up = {
    x: rect.x + (rect.w - w) / 2, y: rect.y + (rect.h - h) / 2 - (weight === "light" ? 4 : 10), w, h,
    corner, edge: Math.min(1.5, corner / 6), glow: 1, ring: held && beat === "ring" ? 0.9 : 0,
    ...{ light: { drop: 5, blur: 12, shade: 0.42 }, normal: { drop: 10, blur: 24, shade: 0.42 }, heavy: { drop: 22, blur: 44, shade: 0.55 } }[weight],
  };
  const unit = 1 / shrink; // Sizes that are to look the same however far the card has shrunk.
  const done = () => (ring.remove(), card.remove(), lifted.remove());
  look(flat);
  if (held && beat === "reading") {
    // A highlighter runs along each line in reading order, as fast as the light crosses a picture.
    const step = Math.min(60, (440 * 0.6) / lines.length);
    lines.forEach((line, i) => {
      const pad = Math.max(1, line.h * 0.08);
      const bar = place(el("i", "highlight"), {
        left: line.x - rect.x - 2 * unit, top: line.y - rect.y - pad, width: line.w + 4 * unit, height: line.h + pad * 2,
        "border-radius": Math.min(3 * unit, (line.h + pad * 2) / 4),
      });
      face.append(bar);
      riders.push(bar);
      bar.animate([{ scale: "0 1" }, { scale: "1 1" }], { duration: 160, delay: i * step, easing: "ease-out", fill: "backwards" });
    });
  }
  let sticker = null;
  if (held && beat === "subject") {
    // The subject steps off with a white edge as the rest dims.
    const veil = el("i", "veil");
    face.append(veil);
    riders.push(veil);
    veil.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 200 });
    sticker = subjectPicture.cloneNode();
    sticker.alt = "";
    // Only what was captured of it, as the app cuts it from the capture.
    const cut = [rect.y - subject.y, subject.x + subject.w - rect.x - rect.w, subject.y + subject.h - rect.y - rect.h, rect.x - subject.x];
    place(sticker, {
      left: subject.x - rect.x, top: subject.y - rect.y, width: subject.w, height: subject.h,
      "clip-path": `inset(${cut.map((side) => Math.max(0, side) + "px").join(" ")})`,
      filter: `drop-shadow(0 0 ${1.2 * unit}px #fff) drop-shadow(0 0 ${0.8 * unit}px #fff) drop-shadow(0 ${6 * unit}px ${8 * unit}px rgb(0 0 0 / 0.4))`,
    });
    stand.append(sticker);
    sticker.animate([{ transform: "none" }, { transform: `translateY(${-18 * unit}px) scale(1.07)` }], { duration: 300, easing: "cubic-bezier(0.34, 1.5, 0.64, 1)", fill: "forwards" });
  }
  await tween(420, (t) => look(mix(flat, up, t)), { ease: springs[weight] });
  if (shelfComing) await sleep(300);
  if (flown !== epoch) return done();

  item.arriving = true;
  shelf.add(item, about.origin, about.icon, batch);
  $(".shelf-list", shelfRoot).scrollTop = 0;
  const target = rectOf(shelf.cell(item.id));
  const landed = { ...target, corner: 7, edge: 0.5, drop: 0.5, blur: 1.5, shade: 0.14, glow: 0, ring: 0 };
  const a = middle(up);
  const b = middle(landed);
  const distance = Math.hypot(b.x - a.x, b.y - a.y);
  const over = { x: a.x + (b.x - a.x) * 0.75, y: Math.min(a.y, b.y) - riseOf(distance, weight, calm) };
  const most = calm === "slide" ? 0 : weight === "heavy" ? 0.04 : 0.09;
  const lean = Math.max(-most, Math.min((b.x - a.x) / 6000, most));
  const time = glideTime(distance, weight, calm);
  for (const rider of riders) rider.animate([{ opacity: 1 }, { opacity: 0 }], { duration: time * 0.4, delay: time * 0.6, fill: "forwards" });
  if (sticker) {
    // A little ahead of its photo the way it goes, then back into it.
    const raised = `translateY(${-18 * unit}px) scale(1.07)`;
    const ahead = `translate(${Math.max(-24, Math.min(24, (b.x - a.x) / 30)) * unit}px, ${-28 * unit}px) scale(1.07)`;
    sticker.animate([{ transform: raised, easing: "ease-out" }, { transform: ahead, easing: "ease-in" }, { transform: "none" }], { duration: time, fill: "forwards" });
    sticker.animate([{ opacity: 1 }, { opacity: 0 }], { duration: time * 0.4, delay: time * 0.6, fill: "forwards" });
  }
  await tween(time, (t) => {
    const l = mix(up, landed, t);
    l.x = (1 - t) ** 2 * a.x + 2 * (1 - t) * t * over.x + t * t * b.x - l.w / 2;
    l.y = (1 - t) ** 2 * a.y + 2 * (1 - t) * t * over.y + t * t * b.y - l.h / 2;
    l.lean = lean * Math.sin(Math.PI * t);
    l.ring = Math.max(0, up.ring * (1 - t * 3.5));
    look(l);
  }, { ease: calm === "slide" ? straight : weight === "heavy" ? weighty : carried });
  if (flown !== epoch) return done();

  // Pressed into its place with a ripple round the cell: a small thing squashes, a big one
  // settles without a bounce. One that slid in late in a run just stops.
  if (calm !== "slide") {
    const ripple = place(el("div", "ripple"), (({ x, y, w: width, h: height }) => ({ left: x, top: y, width, height }))(grow(target, weight === "heavy" ? 13 : 9)));
    flight.append(ripple);
    ripple.animate([{ opacity: 0 }, { opacity: 1 }, { opacity: 0 }], { duration: 440 }).finished.then(() => ripple.remove());
    if (held && beat === "reading") {
      // The cell says it was read, for a moment.
      const badge = place(el("span", "flight-badge", "Aa"), { right: size().w - target.x - target.w + 3, bottom: size().h - target.y - target.h + 3 });
      flight.append(badge);
      badge.animate([
        { opacity: 0, scale: 0.6 }, { opacity: 1, scale: 1.08, offset: 0.25 }, { opacity: 1, scale: 1, offset: 0.55 }, { opacity: 0, scale: 1 },
      ], { duration: 510, delay: 40, easing: "ease-out", fill: "backwards" }).finished.then(() => badge.remove());
    }
    const presses = {
      light: [[1, 1], [1.14, 0.84], [0.95, 1.06], [1, 1]],
      normal: [[1, 1], [0.94, 0.94], [1.02, 1.02], [1, 1]],
      heavy: [[1, 1], [0.95, 0.95], [1, 1]],
    }[weight];
    const steps = presses.length - 1;
    await tween(220, (t) => {
      const i = Math.min(Math.floor(t * steps), steps - 1);
      const [from, to] = [presses[i], presses[i + 1]];
      const k = t * steps - i;
      look({ ...landed, sx: from[0] + (to[0] - from[0]) * k, sy: from[1] + (to[1] - from[1]) * k });
    }, { ease: (t) => t });
  }
  item.arriving = false;
  if (flown === epoch) shelf.render();
  done();
}

/* ---------- Freezing, picking and marking ---------- */

let picking = null; // The frozen screen: `{ window, mark, rect, marks, picks, levels, level, dragging, editing, edit }`.
const touch = matchMedia("(pointer: coarse)").matches;
let lastPointer = touch ? "touch" : "mouse";

/**
 * What the pointer could mean at `p`, smallest first and each noticeably larger than the one
 * before: the page's own parts, then the window. With `within`, only what lies inside it.
 */
function levelsAt(p, within) {
  const parts = $$("[data-name]", scene).map((node) => ({ rect: rectOf(node), name: node.dataset.name, kind: node.dataset.kind }));
  const windows = [[browser, "Safari"], [slack, "Slack"]].map(([node, name]) => ({ rect: rectOf(node), name, window: true }));
  return [...parts, ...windows]
    .filter((thing) => inside(p, thing.rect) && (!within || contains(within, thing.rect)))
    .sort((a, b) => area(a.rect) - area(b.rect))
    .reduce((all, thing) => (all.length && area(thing.rect) < area(all.at(-1).rect) * 1.25 ? all : [...all, thing]), []);
}

/** What a click would put a box round while marking: a part of the pick, but not all of it. */
const thingAt = (p) => levelsAt(p, picking.rect).find((thing) => !thing.window && area(thing.rect) < area(picking.rect) * 0.8);
const boxOf = (thing) => ({ ...grow(thing.rect, 4), note: "" });

const pickHint = "Scroll or press ↑ or ↓ to adjust the selection. Click to capture.";

function startPicking(from) {
  endPicking();
  loadSubject();
  // A button that began this keeps the keys: ↑ and ↓ are for the pick.
  if (screen.contains(document.activeElement)) document.activeElement.blur();
  chapter(0, 4800);
  picking = { window: false, mark: false, marks: null, picks: null, levels: [], level: 0, dragging: false, editing: null };
  freeze.hidden = false;
  pickBar.hidden = false;
  syncBar();
  setPick(null, from);
  say(pickHint);
}

function endPicking() {
  picking = null;
  for (const node of [freeze, pickBar, manyBar, markBar, hoverBox, sizeBadge, noteField]) node.hidden = true;
  noteInput.value = "";
  marksLayer.replaceChildren();
  picked.classList.remove("on", "glide");
  chapter(-1);
}

function syncBar() {
  for (const [act, on] of [["area", !picking.window], ["window", picking.window], ["mark", picking.mark]]) {
    $(`[data-act="${act}"]`, pickBar).classList.toggle("on", on);
  }
}

/** What a thing is, as an icon and a word, with arrows when scrolling goes to something else. */
function labelOf(target) {
  const name = target.window ? target.name : target.kind[0].toUpperCase() + target.kind.slice(1);
  const label = [target.window ? el("i", `src ${name.toLowerCase()}`) : icon(`kind-${target.kind}`), el("b", "", name)];
  if (!picking.window && picking.levels.length > 1) label.push(el("small", "", "↑↓"));
  return label;
}

function badgeAt(r, ...content) {
  const { w } = size();
  sizeBadge.replaceChildren(...content);
  // Below it, or above where the screen ends, or else inside.
  const room = size().h - 90; // The bar along the bottom is in the way.
  const top = r.y + r.h + 34 < room ? r.y + r.h + 10 : r.y - 34 > 4 ? r.y - 34 : r.y + 10;
  place(sizeBadge, { left: Math.min(Math.max(r.x + r.w / 2, 80), w - 80), top });
  sizeBadge.hidden = false;
}

/** The thing a drag has gone roughly round, with the same margin on every side, if it is near one. */
function fitted(r) {
  for (const { rect: thing } of levelsAt(middle(r))) {
    const gaps = [thing.x - r.x, thing.y - r.y, r.x + r.w - thing.x - thing.w, r.y + r.h - thing.y - thing.h];
    const margin = gaps.reduce((sum, gap) => sum + gap, 0) / 4;
    if (gaps.every((gap) => Math.abs(gap - margin) <= 12) && margin > -8 && margin < 40) return grow(thing, margin < 6 ? 0 : Math.round(margin));
  }
  return null;
}

/** A drag, set where it is, or on the clean fit it has come near. */
function setPick(rect, from = { x: size().w / 2, y: size().h / 2 }, fit = false) {
  const r = rect || { ...from, w: 0, h: 0 };
  picked.classList.toggle("glide", fit);
  picked.classList.toggle("fit", fit);
  place(picked, { left: r.x, top: r.y, width: r.w, height: r.h, "border-radius": 0 });
  const real = r.w > 1 && r.h > 1;
  picked.classList.toggle("on", real);
  sizeBadge.hidden = !real || !!picking.marks;
  if (real && !picking.marks) badgeAt(r, `${Math.round(r.w)} × ${Math.round(r.h)}`);
}

/** What a click would take: the screen dims round it, a frame glides to it and a label says what it is. */
function lightUp(target, kind = "take", pointer = at) {
  const marking = kind === "mark";
  hoverBox.hidden = !target;
  if (!marking) {
    const r = target?.rect ?? { ...pointer, w: 0, h: 0 };
    picked.classList.remove("on");
    picked.classList.add("glide");
    place(picked, { left: r.x, top: r.y, width: r.w, height: r.h, "border-radius": target ? (target.window ? 12 : 7) : 0 });
  }
  if (!target || marking) sizeBadge.hidden = true;
  if (!target) return;
  const { x, y, w, h } = target.rect;
  hoverBox.className = "hover-window" + (target.window ? " window" : "") + (marking ? " mark" : "");
  place(hoverBox, marking ? { left: x, top: y, width: w, height: h } : { left: x - 2, top: y - 2, width: w + 4, height: h + 4 });
  if (!marking) badgeAt(target.rect, ...labelOf(target));
}

/** The pointer moved over the frozen screen: light up what is under it, smallest thing first. */
function aim(p) {
  if (!picking || picking.marks || picking.window || picking.dragging) return;
  const levels = levelsAt(p);
  if (levels[0]?.rect.x !== picking.levels[0]?.rect.x || levels[0]?.rect.y !== picking.levels[0]?.rect.y) picking.level = 0;
  picking.levels = levels;
  picking.level = Math.min(picking.level, Math.max(levels.length - 1, 0));
  lightUp(levels[picking.level], "take", p);
}

function aimMark(p) {
  if (!picking?.marks) return;
  lightUp(inside(p, picking.rect) ? thingAt(p) : null, "mark", p);
}

const canStep = (dir) =>
  picking && !picking.marks && !picking.window && !picking.dragging && picking.level + dir >= 0 && picking.level + dir < picking.levels.length;

/** One level larger (1) or smaller (-1). Says whether there was one. */
function bump(dir) {
  if (!canStep(dir)) return false;
  picking.level += dir;
  lightUp(picking.levels[picking.level]);
  return true;
}

/** Several from one frozen screen: until they are saved, each click or drag adds one or takes it out again. */
function setCollecting(on) {
  if (!picking || picking.marks || picking.picks?.length) return;
  picking.picks = on ? [] : null;
  picking.mark = false;
  setWindowMode(false);
  pickBar.hidden = on;
  manyBar.hidden = !on;
  renderPicks();
  say(on ? "Pick as many as you like, then save them together." : pickHint);
}

function renderPicks() {
  const picks = picking.picks ?? [];
  marksLayer.replaceChildren(...picks.map(({ rect, corner }, i) =>
    place(el("div", "pick-box", el("b", "", String(i + 1))), { left: rect.x, top: rect.y, width: rect.w, height: rect.h, "border-radius": corner })));
  $('[data-act="undo"]', manyBar).disabled = !picks.length;
  $('[data-act="back"]', manyBar).hidden = picks.length > 0;
  const save = $('[data-act="save"]', manyBar);
  save.hidden = !picks.length;
  $("span", save).textContent = `Save ${picks.length}`;
}

function togglePick(rect, corner = 0) {
  const same = picking.picks.findIndex((pick) => ["x", "y", "w", "h"].every((side) => Math.abs(pick.rect[side] - rect[side]) < 1));
  if (same < 0) picking.picks.push({ rect, corner });
  else picking.picks.splice(same, 1);
  renderPicks();
}

function undoPick() {
  picking.picks.pop();
  renderPicks();
}

function savePicks() {
  if (picking?.picks?.length) land(picking.picks.map(({ rect }) => capture(rect)));
}

/** A click without a drag takes what is lit. With ⌥ or Mark it points at it instead. */
function click(event) {
  const target = picking.levels[picking.level];
  if (picking.picks) {
    if (target) togglePick(target.rect, target.window ? 12 : 7);
  } else if (!target) {
    endPicking();
    say("Click the video or a message.");
  } else if (picking.mark || event.altKey) startMarking(target.rect);
  else take(target.rect);
}

function setWindowMode(on) {
  if (!picking || picking.marks) return;
  picking.window = on;
  hoverBox.hidden = true;
  setPick(null);
  syncBar();
}

function startMarking(rect) {
  chapter(1, 4200);
  picking.marks = [];
  picking.editing = null;
  picking.dragging = false;
  picking.rect = rect;
  setPick(rect);
  pickBar.hidden = true;
  hoverBox.hidden = true;
  markBar.hidden = false;
  // Along the bottom, unless the pick reaches down there.
  const low = rect.y + rect.h > size().h - 110;
  place(markBar, { top: low ? "44px" : "", bottom: low ? "auto" : "" });
  say(playing ? "⌥ lets you mark the screenshot." : "Click or drag to mark an area, then type a note.");
}

function renderMarks() {
  const shown = picking.marks.map((mark, i) => (i === picking.editing ? { ...mark, note: "" } : mark));
  marksLayer.replaceChildren(...markNodes(picking.draft ? [...shown, picking.draft] : shown));
}

/** A new mark, with its note ready to type beside the number. */
function addMark(mark) {
  picking.marks.push(mark);
  picking.editing = picking.marks.length - 1;
  renderMarks();
  const box = mark.w > 4 && mark.h > 4;
  place(noteField, { left: (box ? mark.x - 7 : mark.x) + 14, top: (box ? mark.y - 7 : mark.y) - 11 });
  noteInput.value = "";
  noteField.hidden = false;
  if (!playing && lastPointer !== "touch") noteInput.focus({ preventScroll: true });
}

function finishNote() {
  if (!picking?.marks || picking.editing === null) return;
  picking.marks[picking.editing].note = noteInput.value.trim();
  picking.editing = null;
  noteField.hidden = true;
  noteInput.value = "";
  renderMarks();
}

function undoMark() {
  finishNote();
  picking.marks.pop();
  renderMarks();
}

function copyMarked() {
  if (!picking?.marks) return;
  finishNote();
  const { rect, marks, edit } = picking;
  if (!edit) return take(rect, marks);
  const before = edit.node;
  edit.node = () => {
    const picture = before();
    picture.append(...markNodes(marks, edit.area, marks.length > 1));
    return picture;
  };
  edit.marks = marks.length;
  endPicking();
  shelf.render();
}

/** Follows the pointer from a press until it is let go. */
function drag(move, done) {
  const moved = (event) => move(pointOf(event), event);
  const ended = (event) => {
    removeEventListener("pointermove", moved);
    removeEventListener("pointerup", ended);
    removeEventListener("pointercancel", ended);
    at = pointOf(event);
    done(at, event);
  };
  addEventListener("pointermove", moved);
  addEventListener("pointerup", ended);
  addEventListener("pointercancel", ended);
}

/** A press on the frozen screen is a click on what is lit, or, once the pointer has moved, a drag. */
function dragArea(start) {
  drag(
    (p, event) => {
      if (!picking || picking.marks) return;
      if (!picking.dragging) {
        if (Math.hypot(p.x - start.x, p.y - start.y) < 6) return; // A slip of the hand is still a click.
        picking.dragging = true;
        hoverBox.hidden = true;
      }
      const raw = span(start, p), fit = event.metaKey ? null : fitted(raw);
      setPick(fit ?? raw, start, !!fit);
    },
    (p, event) => {
      if (!picking || picking.marks) return;
      const dragged = picking.dragging;
      picking.dragging = false;
      if (event.type === "pointercancel") {
        endPicking();
        say("Canceled. Click to try again.");
      } else if (!dragged) click(event);
      else {
        const raw = span(start, p), box = (!event.metaKey && fitted(raw)) || raw;
        if (picking.picks) {
          if (box.w > 4 && box.h > 4) togglePick(box);
          setPick(null);
          aim(p);
        } else if (picking.mark || event.altKey) startMarking(box);
        else take(box);
      }
    },
  );
}

const windowAt = (p) => [slack, browser].find((node) => inside(p, rectOf(node)));
const windowLevel = (node) => node && { rect: rectOf(node), name: node === slack ? "Slack" : "Safari", window: true };

freeze.addEventListener("pointerdown", (event) => {
  if (!picking || event.button !== 0 || event.target.closest(".mark-input")) return;
  event.preventDefault();
  const p = pointOf(event);
  if (playing) {
    takeOver();
    startPicking(p);
  }
  if (event.shiftKey) setCollecting(true);
  if (picking.marks) {
    if (!inside(p, picking.rect)) return;
    finishNote();
    const within = (q) => ({
      x: Math.min(Math.max(q.x, picking.rect.x), picking.rect.x + picking.rect.w),
      y: Math.min(Math.max(q.y, picking.rect.y), picking.rect.y + picking.rect.h),
    });
    drag(
      (q) => {
        if (!picking?.marks) return;
        picking.draft = span(p, within(q));
        renderMarks();
      },
      (q) => {
        if (!picking?.marks) return;
        const box = span(p, within(q));
        const thing = thingAt(q);
        picking.draft = null;
        // A drag draws a box, a click boxes what is under it, and a click on bare ground marks the spot.
        addMark(box.w > 4 && box.h > 4 ? { ...box, note: "" } : thing ? boxOf(thing) : { ...p, w: 0, h: 0, note: "" });
      },
    );
  } else if (picking.window) {
    const target = windowAt(p);
    if (!target) return;
    if (picking.picks) togglePick(rectOf(target), 12);
    else if (picking.mark || event.altKey) startMarking(rectOf(target));
    else take(rectOf(target));
  } else {
    aim(p);
    dragArea(p);
  }
});

freeze.addEventListener("pointermove", (event) => {
  if (!picking || playing || picking.dragging) return;
  const p = pointOf(event);
  if (picking.marks) aimMark(p);
  else if (picking.window) lightUp(windowLevel(windowAt(p)), "take", p);
  else aim(p);
});

// Scrolling over the frozen screen goes larger or smaller. At either end the page scrolls as usual.
let spun = 0;
freeze.addEventListener("wheel", (event) => {
  const dir = event.deltaY < 0 ? 1 : -1;
  if (playing || !canStep(dir)) return;
  event.preventDefault();
  spun -= event.deltaY;
  if (Math.abs(spun) < 24) return;
  bump(spun > 0 ? 1 : -1);
  spun = 0;
}, { passive: false });

screen.addEventListener("pointerdown", (event) => {
  lastPointer = event.pointerType;
  if (picking || event.pointerType === "touch" || event.button !== 0) return;
  if (!event.target.closest(".scene") || event.target.closest("button, .composer")) return;
  event.preventDefault();
  const p = pointOf(event);
  takeOver();
  startPicking(p);
  if (event.shiftKey) setCollecting(true);
  aim(p);
  dragArea(p);
});

screen.addEventListener("click", (event) => {
  const button = event.target.closest("button");
  if (button?.matches("[data-glyph]")) {
    takeOver();
    shelfRoot.classList.toggle("away");
    return;
  }
  const act = button?.closest(".bar") && button.dataset.act;
  if (act) {
    takeOver(true);
    if (!picking) return;
    if (act === "copy") copyMarked();
    else if (act === "undo") picking.picks ? undoPick() : undoMark();
    else if (act === "multiple" || act === "back") setCollecting(act === "multiple");
    else if (act === "save") savePicks();
    else if (act === "area" || act === "window") setWindowMode(act === "window");
    else if (act === "mark") {
      picking.mark = !picking.mark;
      syncBar();
    } else if (act === "screen") take({ x: 0, y: 0, w: size().w, h: size().h });
    else {
      endPicking();
      if (act === "video") showRecording();
      else say("Canceled. Click to try again.");
    }
    return;
  }
  // A finger cannot drag a box and scroll the page too, so a tap picks the thing tapped.
  const block = lastPointer === "touch" && !picking && event.target.closest(".scene [data-name]");
  if (block) {
    takeOver();
    take(rectOf(block));
  }
});

addEventListener("keydown", (event) => {
  if (!picking || playing) return;
  const typing = event.target === noteInput;
  if (event.key === "Escape") endPicking();
  else if (picking.marks) {
    if (event.key === "Enter") {
      // Return finishes a note, and with none being typed it copies. ⌘Return copies at once.
      event.preventDefault();
      if (typing) finishNote();
      if (!typing || event.metaKey) copyMarked();
    } else if (event.key === "Backspace" && !typing) undoMark();
  } else if (picking.picks && event.key === "Enter") {
    event.preventDefault();
    savePicks();
  } else if (picking.picks && event.key === "Backspace") undoPick();
  else if (event.code === "Space") {
    event.preventDefault();
    setWindowMode(true);
  } else if (event.key === "ArrowUp" || event.key === "ArrowDown") {
    if (bump(event.key === "ArrowUp" ? 1 : -1)) event.preventDefault();
  }
});
addEventListener("keyup", (event) => {
  if (picking && !playing && event.code === "Space") setWindowMode(false);
});

/* ---------- Dragging out, and what arrives ---------- */

/** As in the app: the thumbnail lifts off its cell and turns into the picture that will arrive. */
function makeGhost(item, cell) {
  const from = rectOf(cell);
  const face = item.node();
  const node = el("div", "ghost", sentPicture(item), el("div", "ghost-thumb", face));
  screen.append(node);
  const { w, h } = rectOf(node);
  cover(face, item.w, item.h, w, h);
  if (!still) {
    place(node, { scale: from.w / w });
    node.offsetWidth; // It starts at the cell's size, then grows.
    place(node, { scale: 1 });
  }
  node.classList.add("held");
  slack.classList.add("wanted");
  return { node, w, h };
}
const moveGhost = (ghost, p) => place(ghost.node, { left: p.x - ghost.w / 2, top: p.y - ghost.h / 2 });

function dropGhosts() {
  for (const node of $$(".ghost", screen)) node.remove();
  slack.classList.remove("wanted", "over");
}

function press(item, cell, event) {
  if (event.button !== 0 || event.pointerType === "touch" || event.target.closest("button")) return;
  event.preventDefault();
  const start = pointOf(event);
  let ghost = null;
  drag(
    (p) => {
      if (!ghost && Math.hypot(p.x - start.x, p.y - start.y) < 6) return;
      if (!ghost) {
        takeOver();
        ghost = makeGhost(item, cell);
      }
      moveGhost(ghost, p);
      slack.classList.toggle("over", inside(p, rectOf(slack)));
    },
    (p, end) => {
      if (!ghost) return;
      cell.dataset.dragged = "1";
      setTimeout(() => delete cell.dataset.dragged);
      dropGhosts();
      if (end.type === "pointerup" && inside(p, rectOf(slack))) send(item);
    },
  );
}

/** What Sam says with a picture, and what Maya answers. */
function chatter(item) {
  if (item.kind === "capture") {
    const { spot: onSpot, frame: onFrame, video, chat } = item.about;
    if (onSpot && item.marks) return ["Lisbon? We can take this tram to the viewpoint.", "I’m in."];
    if (onSpot) return ["That tram. Lisbon?", "yes please."];
    if (onFrame) return ["May trip idea: Lisbon.", "booking flights."];
    if (video) return ["Found a good Lisbon video.", "watching it tonight."];
    if (chat) return ["A screenshot of this very channel.", "very meta."];
    return ["Here is what I mean.", "got it."];
  }
  return {
    scene: ["May trip idea: Lisbon.", "booking flights."],
    viewpoint: ["Sunset spot for night one.", "I’m so there."],
    map: ["The walking route for day one.", "all downhill? love it."],
    flat: ["This flat has the best view.", "book it."],
    loft: ["Or this loft?", "the terrace wins."],
  }[item.kind];
}

function message(who, name, time, ...body) {
  const node = el("div", "msg new", el("i", "av " + who, name[0]), el("div", "", el("p", "", el("b", "", name), el("time", "", time)), ...body));
  node.dataset.name = "the message";
  node.dataset.kind = "group";
  return node;
}

/** The picture as it lands in the channel: with its strip, which says where it is from. */
function sentPicture(item) {
  const aspect = item.w / item.h;
  const width = Math.round(Math.min(262, Math.max(190, 176 * aspect)));
  const height = Math.round(Math.min(176, width / aspect));
  const face = item.node();
  cover(face, item.w, item.h, width, height);
  const [title, url, meta] = item.strip;
  let app;
  if (meta.startsWith("Safari")) {
    app = el("img");
    app.src = "/assets/safari.png";
    app.alt = "";
  } else app = el("i", "src " + item.icon);
  const lockup = el("img", "lockup");
  lockup.src = "/assets/lockup.png";
  lockup.alt = "Snapario.com";
  const caption = el("figcaption", "", app, el("p", "", el("b", "", title), url ? el("span", "", url) : null, el("span", "", meta)), lockup);
  return place(el("figure", "sent", place(el("div", "sent-pic", face), { height }), caption), { width });
}

function clearComposer() {
  attach.hidden = true;
  attach.replaceChildren();
  typed.textContent = "";
  placeholder.hidden = false;
  post.classList.remove("ready", "pressed");
}

let sending = 0;
async function send(item, posted) {
  const token = ++sending;
  const stale = () => token !== sending;
  const [text, reply] = chatter(item);
  chapter(3, 3600);
  clearComposer();
  const face = item.node();
  cover(face, item.w, item.h, 84, 56);
  attach.append(face);
  attach.hidden = false;
  placeholder.hidden = true;
  for (let i = 1; i <= text.length; i++) {
    typed.textContent = still ? text : text.slice(0, i);
    if (still) break;
    await sleep(24);
    if (stale()) return;
  }
  post.classList.add("ready");
  await sleep(380);
  if (stale()) return;
  post.classList.add("pressed");
  await sleep(140);
  if (stale()) return;
  log.append(message("sam", "Sam Rivera", "21:02", el("p", "", text), sentPicture(item)));
  clearComposer();
  Object.assign(item, { used: true, usedIn: "Slack", justUsed: !still });
  shelf.render();
  posted?.();
  while (log.children.length > 6) log.firstElementChild.remove();
  await sleep(1300);
  if (stale()) return;
  const answer = message("maya", "Maya Chen", "21:03", el("p", "", reply));
  log.append(answer);
  await sleep(750);
  if (stale()) return;
  answer.lastElementChild.append(el("span", "reaction", "👀 2"));
  if (!playing) say("The source appears below the screenshot.");
}

/* ---------- The show ---------- */

let playing = false;
let wanted = !still;
let visible = false;

function reset() {
  epoch++;
  sending++;
  endPicking();
  flight.replaceChildren();
  keycast.replaceChildren();
  showPointer(false);
  dropGhosts();
  clearComposer();
  log.replaceChildren(...firstMessages);
  shelfRoot.classList.remove("away");
  shelf.reset();
}

function stop() {
  run++;
  playing = false;
}

/** The visitor touched the demo: the show stops and everything stays theirs to use. */
function takeOver(keepPicking = false) {
  if (!playing) return;
  stop();
  wanted = false;
  sending++;
  keycast.replaceChildren();
  showPointer(false);
  dropGhosts();
  clearComposer();
  if (!keepPicking) endPicking();
  shelfRoot.classList.remove("away");
  syncPlay();
  say(touch ? "Tap the video to take a screenshot." : "Your turn. Click anything to capture it.");
}

async function act(token) {
  say(touch ? "Tap the video to take a screenshot." : "Try it here. Click the tram to take a screenshot.");
  await wait(1100, token);
  const { w, h } = size();
  pointerTo({ x: w * 0.56, y: h * 0.82 });
  showPointer(true);
  await wait(300, token);
  keys("⌘", "3");
  await wait(320, token);
  startPicking(at);
  say("⌘3 freezes the screen, even mid-video.");
  await wait(450, token);

  // Over the video's title, then the tram in it: whatever is under the pointer lights up.
  const reach = async (node, ms) => {
    const from = at;
    const to = middle(rectOf(node));
    await tween(ms, (t) => {
      pointerTo(mix(from, to, t));
      if (picking.marks) aimMark(at);
      else aim(at);
    }, { token });
    alive(token);
  };
  await reach($(".yt-title", scene), 900);
  say("Point at the tram.");
  await wait(650, token);
  await reach(spot, 800);
  await wait(650, token);
  keys("↑");
  bump(1);
  say("↑ selects more. ↓ selects less.");
  await wait(1100, token);
  keys("⌥");
  await wait(420, token);
  click({ altKey: true });
  showPointer(true);
  await wait(450, token);

  // Click the tram to box it, and type what is meant.
  await reach(spot, 650);
  await wait(500, token);
  const tram = thingAt(at);
  addMark(boxOf(tram));
  say("Add a note beside the tram.");
  await wait(450, token);
  const words = "Take this tram up";
  for (let i = 1; i <= words.length; i++) {
    noteInput.value = words.slice(0, i);
    await wait(48, token);
  }
  await wait(500, token);
  keys("⌘", "↩");
  await wait(380, token);
  const taking = copyMarked();
  say("The screenshot lands on the shelf.");
  const item = await taking;
  alive(token);
  await wait(550, token);

  const cell = shelf.cell(item.id);
  await glide(middle(rectOf(cell)), 600, token);
  await wait(220, token);
  const ghost = makeGhost(item, cell);
  say("Drag it straight into Slack.");
  const from = at;
  const to = middle(rectOf(composer));
  await tween(950, (t) => {
    pointerTo(mix(from, to, t));
    moveGhost(ghost, at);
    slack.classList.toggle("over", inside(at, rectOf(slack)));
  }, { token });
  alive(token);
  dropGhosts();
  const sent = send(item, () => {
    shelfRoot.classList.add("away");
    say("The source appears below the screenshot.");
  });
  await wait(700, token);
  showPointer(false);
  await sent;
  alive(token);
  await wait(4600, token);
}

async function show() {
  const token = ++run;
  playing = true;
  syncPlay();
  try {
    for (;;) {
      reset();
      await act(token);
    }
  } catch (error) {
    if (error !== Stopped) throw error;
  }
}

function syncPlay() {
  $("use", playButton).setAttribute("href", playing ? "#i-pause" : "#i-play");
  playButton.setAttribute("aria-label", playing ? "Pause the demo" : "Play the demo");
  // Not read out while it changes by itself.
  hint.setAttribute("aria-live", playing ? "off" : "polite");
}

/** Plays only while it is on screen. */
function follow() {
  const should = wanted && visible && !document.hidden;
  if (should && !playing) show();
  else if (!should && playing) {
    stop();
    reset();
    syncPlay();
  }
}

playButton.addEventListener("click", () => {
  wanted = !playing;
  if (playing) {
    stop();
    reset();
    syncPlay();
    say(touch ? "Paused. Tap the video to try it." : "Paused. Click to try it yourself.");
  } else show();
});
replayButton.addEventListener("click", () => {
  wanted = true;
  stop();
  show();
});

if (still) {
  playButton.hidden = true;
  replayButton.hidden = true;
  say(touch ? "Tap the video to take a screenshot." : "Click the tram, then drag the screenshot into Slack.");
} else {
  syncPlay();
  new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    follow();
  }, { threshold: 0.25 }).observe(mac);
  document.addEventListener("visibilitychange", follow);
}
