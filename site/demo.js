// The made-up Mac under the headline. It plays one capture from a travel video into a Slack
// channel, and hands over to the visitor the moment they touch it.
import { $, $$, el, place, still, cover, markNodes, Shelf, sampleShelf, newItem } from "./shelf.js";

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
const pickBar = $('[data-bar="pick"]');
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
    more: () => shelf.say("In the app: capture, record, clear and settings."),
    hide: () => {
      takeOver();
      shelfRoot.classList.add("away");
      say("Click the Snapario square in the menu bar to bring the shelf back.");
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

const showRecording = () => $('[data-art="record"]').scrollIntoView({ block: "center" });

/* ---------- Taking a picture ---------- */

/** A drawing of what is on screen now inside `rect`, made again for every place that shows it. */
function shotOf(rect, marks) {
  const frozen = scene.cloneNode(true);
  const { w, h } = size();
  return () => {
    const copy = place(frozen.cloneNode(true), { width: w, height: h, transform: `translate(${-rect.x}px, ${-rect.y}px)` });
    return place(el("div", "shot", copy, ...markNodes(marks, rect)), { width: rect.w, height: rect.h });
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
  const when = "11 Dec 2026 at 15:00";
  if (about.video)
    return { ...about, origin: "youtube.com", icon: "yt", strip: ["48 hours in Lisbon - YouTube", "youtube.com/watch?v=7hQ2", "Safari · " + when] };
  if (about.chat) return { ...about, origin: "Slack", icon: "slack", strip: ["# offsite - Acme", "", "Slack · " + when] };
  return { ...about, origin: "Desktop", icon: "desk", strip: ["Screenshot", "", when] };
}

async function take(rect, marks = []) {
  const about = describe(rect);
  const item = newItem({
    w: rect.w, h: rect.h, node: shotOf(rect, marks), area: rect, marks: marks.length, kind: "capture",
    about, icon: about.icon, strip: about.strip, title: about.strip[0], label: "Your capture from " + about.origin,
  });
  endPicking();
  chapter(2, 2100);
  const wasAway = shelfRoot.classList.contains("away");
  shelfRoot.classList.remove("away");
  const visitor = !playing;
  if (still) shelf.add(item, about.origin, about.icon);
  else await fly(item, rect, about, wasAway);
  if (visitor) say("It is on the shelf. Drag it into Slack, or just click it.");
  return item;
}

/** The app's flight: off the page, over in an arc, and set down into its cell. */
async function fly(item, rect, about, shelfComing) {
  const flown = epoch;
  const face = item.node();
  const card = el("div", "card-fly", face);
  flight.append(card);
  const look = (l) => {
    place(card, {
      left: l.x, top: l.y, width: l.w, height: l.h, "border-radius": l.corner,
      "box-shadow": `0 0 0 ${l.edge}px #fff, 0 ${l.drop}px ${l.blur}px rgb(0 0 0 / ${l.shade})`,
      transform: `rotate(${l.lean || 0}rad) scale(${l.press || 1})`,
    });
    cover(face, rect.w, rect.h, l.w, l.h);
  };

  const flat = { ...rect, corner: 0, edge: 0, drop: 0, blur: 0, shade: 0 };
  const shrink = Math.min(0.9, 560 / Math.max(rect.w, rect.h));
  const w = rect.w * shrink;
  const h = rect.h * shrink;
  const short = Math.min(w, h);
  const lifted = {
    x: rect.x + (rect.w - w) / 2, y: rect.y + (rect.h - h) / 2 - 10, w, h,
    corner: Math.min(12, short / 6), edge: Math.min(4, short / 30), drop: 14, blur: 26, shade: 0.34,
  };
  look(flat);
  await tween(420, (t) => look(mix(flat, lifted, t)), { ease: spring });
  if (shelfComing) await sleep(300);
  if (flown !== epoch) return card.remove();

  item.arriving = true;
  shelf.add(item, about.origin, about.icon);
  $(".shelf-list", shelfRoot).scrollTop = 0;
  const target = rectOf(shelf.cell(item.id));
  const landed = { ...target, corner: 7, edge: 0.5, drop: 0.5, blur: 1.5, shade: 0.14 };
  const a = middle(lifted);
  const b = middle(landed);
  const distance = Math.hypot(b.x - a.x, b.y - a.y);
  const over = { x: a.x + (b.x - a.x) * 0.75, y: Math.min(a.y, b.y) - Math.min(150, distance * 0.3) };
  const lean = Math.max(-0.09, Math.min((b.x - a.x) / 6000, 0.09));
  await tween(Math.min(420 + distance / 10, 650), (t) => {
    const l = mix(lifted, landed, t);
    l.x = (1 - t) ** 2 * a.x + 2 * (1 - t) * t * over.x + t * t * b.x - l.w / 2;
    l.y = (1 - t) ** 2 * a.y + 2 * (1 - t) * t * over.y + t * t * b.y - l.h / 2;
    l.lean = lean * Math.sin(Math.PI * t);
    look(l);
  }, { ease: carried });
  if (flown !== epoch) return card.remove();

  const ripple = place(el("div", "ripple"), (({ x, y, w: width, h: height }) => ({ left: x, top: y, width, height }))(grow(target, 9)));
  flight.append(ripple);
  ripple.animate([{ opacity: 0 }, { opacity: 1 }, { opacity: 0 }], { duration: 440 }).finished.then(() => ripple.remove());
  const presses = [1, 0.94, 1.02, 1];
  await tween(220, (t) => {
    const step = Math.min(Math.floor(t * 3), 2);
    look({ ...landed, press: presses[step] + (presses[step + 1] - presses[step]) * (t * 3 - step) });
  }, { ease: (t) => t });
  item.arriving = false;
  if (flown === epoch) shelf.render();
  card.remove();
}

/* ---------- Freezing, picking and marking ---------- */

let picking = null; // The frozen screen: `{ window, mark, rect, marks, draft, edit }`.

function startPicking(from) {
  endPicking();
  chapter(0, 2900);
  picking = { window: false, mark: false, marks: null };
  freeze.hidden = false;
  pickBar.hidden = false;
  syncBar();
  setPick(null, from);
  say("Drag over what you want. Hold ⌥ as you let go to mark it.");
}

function endPicking() {
  picking = null;
  for (const node of [freeze, pickBar, markBar, hoverBox, sizeBadge]) node.hidden = true;
  marksLayer.replaceChildren();
  picked.classList.remove("on");
  chapter(-1);
}

function syncBar() {
  for (const [act, on] of [["area", !picking.window], ["window", picking.window], ["mark", picking.mark]]) {
    $(`[data-act="${act}"]`, pickBar).classList.toggle("on", on);
  }
}

function setPick(rect, from = { x: size().w / 2, y: size().h / 2 }) {
  const r = rect || { ...from, w: 0, h: 0 };
  place(picked, { left: r.x, top: r.y, width: r.w, height: r.h });
  const real = r.w > 1 && r.h > 1;
  picked.classList.toggle("on", real);
  sizeBadge.hidden = !real || !!picking.marks;
  if (!real) return;
  sizeBadge.textContent = `${Math.round(r.w)} × ${Math.round(r.h)}`;
  place(sizeBadge, { left: r.x + r.w / 2, top: r.y + r.h + 34 < size().h ? r.y + r.h + 10 : r.y + r.h - 34 });
}

function setWindowMode(on) {
  if (!picking || picking.marks) return;
  picking.window = on;
  hoverBox.hidden = true;
  setPick(null);
  syncBar();
}

function startMarking(rect) {
  chapter(1, 3000);
  picking.marks = [];
  picking.rect = rect;
  setPick(rect);
  pickBar.hidden = true;
  hoverBox.hidden = true;
  markBar.hidden = false;
  // Along the bottom, unless the pick reaches down there.
  const low = rect.y + rect.h > size().h - 110;
  place(markBar, { top: low ? "44px" : "", bottom: low ? "auto" : "" });
  say("Drag a box, or click a spot. Then press Copy.");
}

function renderMarks() {
  marksLayer.replaceChildren(...markNodes(picking.draft ? [...picking.marks, picking.draft] : picking.marks));
}

function copyMarked() {
  if (!picking?.marks) return;
  const { rect, marks, edit } = picking;
  if (!edit) return void take(rect, marks);
  const before = edit.node;
  edit.node = () => {
    const picture = before();
    picture.append(...markNodes(marks, edit.area));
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
    done(pointOf(event), event);
  };
  addEventListener("pointermove", moved);
  addEventListener("pointerup", ended);
  addEventListener("pointercancel", ended);
}

function dragArea(start) {
  drag(
    (p) => picking && !picking.marks && setPick(span(start, p)),
    (p, event) => {
      if (!picking || picking.marks) return;
      const rect = span(start, p);
      if (event.type === "pointercancel" || rect.w < 6 || rect.h < 6) {
        endPicking();
        say("Drag across the video to capture it.");
      } else if (picking.mark || event.altKey) startMarking(rect);
      else take(rect);
    },
  );
}

const windowAt = (p) => [slack, browser].find((node) => inside(p, rectOf(node)));

freeze.addEventListener("pointerdown", (event) => {
  if (!picking || event.button !== 0) return;
  event.preventDefault();
  const p = pointOf(event);
  if (playing) {
    takeOver();
    startPicking(p);
  }
  if (picking.marks) {
    if (!inside(p, picking.rect)) return;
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
        picking.draft = null;
        picking.marks.push(box.w > 4 && box.h > 4 ? box : { ...p, w: 0, h: 0 });
        renderMarks();
      },
    );
  } else if (picking.window) {
    const target = windowAt(p);
    if (!target) return;
    if (picking.mark || event.altKey) startMarking(rectOf(target));
    else take(rectOf(target));
  } else dragArea(p);
});

freeze.addEventListener("pointermove", (event) => {
  if (!picking?.window || picking.marks) return;
  const target = windowAt(pointOf(event));
  hoverBox.hidden = !target;
  if (!target) return;
  const { x, y, w, h } = rectOf(target);
  place(hoverBox, { left: x, top: y, width: w, height: h });
});

let lastPointer = "mouse";
screen.addEventListener("pointerdown", (event) => {
  lastPointer = event.pointerType;
  if (picking || event.pointerType === "touch" || event.button !== 0) return;
  if (!event.target.closest(".scene") || event.target.closest("button, .composer")) return;
  event.preventDefault();
  const p = pointOf(event);
  takeOver();
  startPicking(p);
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
    else if (act === "undo") {
      picking.marks.pop();
      renderMarks();
    } else if (act === "area" || act === "window") setWindowMode(act === "window");
    else if (act === "mark") {
      picking.mark = !picking.mark;
      syncBar();
    } else if (act === "screen") take({ x: 0, y: 0, w: size().w, h: size().h });
    else {
      endPicking();
      if (act === "video") showRecording();
      else say("Cancelled. Drag across the video to try again.");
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
  if (event.key === "Escape") endPicking();
  else if (picking.marks) {
    if (event.key === "Enter") {
      event.preventDefault();
      copyMarked();
    } else if (event.key === "Backspace") {
      picking.marks.pop();
      renderMarks();
    }
  } else if (event.code === "Space") {
    event.preventDefault();
    setWindowMode(true);
  }
});
addEventListener("keyup", (event) => {
  if (picking && !playing && event.code === "Space") setWindowMode(false);
});

/* ---------- Dragging out, and what arrives ---------- */

function makeGhost(item, cell) {
  const { w, h } = rectOf(cell);
  const face = item.node();
  cover(face, item.w, item.h, w, h);
  const node = place(el("div", "ghost", face), { width: w, height: h });
  screen.append(node);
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
    if (onSpot && item.marks) return ["Lisbon? 1 is the tram up to the viewpoint.", "yes!! I’m in."];
    if (onSpot) return ["That tram. Lisbon?", "yes please."];
    if (onFrame) return ["Offsite idea: Lisbon.", "booking flights."];
    if (video) return ["Found a good Lisbon video.", "watching it tonight."];
    if (chat) return ["A screenshot of this very channel.", "very meta."];
    return ["Here is what I mean.", "got it."];
  }
  return {
    scene: ["Offsite idea: Lisbon.", "booking flights."],
    viewpoint: ["Sunset spot for night one.", "I’m so there."],
    map: ["The walking route for day one.", "all downhill? love it."],
    flat: ["This flat has the best view.", "book it."],
    loft: ["Or this loft?", "the terrace wins."],
  }[item.kind];
}

function message(who, name, time, ...body) {
  return el("div", "msg new", el("i", "av " + who, name[0]), el("div", "", el("p", "", el("b", "", name), el("time", "", time)), ...body));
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
  log.append(message("sam", "Sam Rivera", "15:00", el("p", "", text), sentPicture(item)));
  clearComposer();
  item.used = true;
  shelf.render();
  posted?.();
  while (log.children.length > 6) log.firstElementChild.remove();
  await sleep(1300);
  if (stale()) return;
  const answer = message("maya", "Maya Chen", "15:01", el("p", "", reply));
  log.append(answer);
  await sleep(750);
  if (stale()) return;
  answer.lastElementChild.append(el("span", "reaction", "👀 2"));
  if (!playing) say("It arrived saying where it is from. Capture something else?");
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
  say("Your turn. Drag across the video to capture it.");
}

async function act(token) {
  say("This is live. Drag across the video to capture it yourself.");
  await wait(1100, token);
  const { w, h } = size();
  pointerTo({ x: w * 0.56, y: h * 0.76 });
  showPointer(true);
  await wait(300, token);
  keys("⌘", "3");
  await wait(320, token);
  startPicking(at);
  showPointer(true, true);
  say("⌘3 freezes the screen, even mid-video.");
  await wait(450, token);

  const area = rectOf(frame);
  const corner = { x: area.x, y: area.y };
  await glide(corner, 650, token);
  await wait(120, token);
  const far = { x: area.x + area.w, y: area.y + area.h };
  await tween(950, (t) => {
    pointerTo(mix(corner, far, t));
    setPick(span(corner, at));
  }, { token });
  alive(token);
  keys("⌥");
  await wait(420, token);
  startMarking(area);
  showPointer(true);
  await wait(300, token);

  // A box round the tram.
  const box = grow(rectOf(spot), 5);
  await glide({ x: box.x, y: box.y }, 450, token);
  showPointer(true, true);
  await tween(520, (t) => {
    pointerTo(mix({ x: box.x, y: box.y }, { x: box.x + box.w, y: box.y + box.h }, t));
    picking.draft = span(box, at);
    renderMarks();
  }, { token });
  alive(token);
  picking.draft = null;
  picking.marks.push(box);
  renderMarks();
  await wait(550, token);

  showPointer(true);
  const copy = $('[data-act="copy"]', markBar);
  await glide(middle(rectOf(copy)), 520, token);
  await wait(180, token);
  const taking = take(picking.rect, picking.marks);
  say("It flies to the shelf, beside what you already have.");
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
    say("It arrives saying where it is from, and the shelf steps aside.");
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
    say("Paused. Drag across the video to capture it yourself.");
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
  say("Drag across the video to capture it, then drag it into Slack.");
} else {
  syncPlay();
  new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    follow();
  }, { threshold: 0.25 }).observe(mac);
  document.addEventListener("visibilitychange", follow);
}
