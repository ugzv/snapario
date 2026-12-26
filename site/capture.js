// Freezing this page and taking things off it, the way the app does it with a screen: point and
// the thing under the pointer lights up, scroll for a larger one, click to take it, drag for an area.
import { $$, el, icon, place } from "./shelf.js";
import { boxOf, middle, grow, area, span, inside } from "./flight.js";

const contains = (outer, r) => r.x >= outer.x - 3 && r.y >= outer.y - 3 && r.x + r.w <= outer.x + outer.w + 3 && r.y + r.h <= outer.y + outer.h + 3;
export const overlap = (a, b) =>
  Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x)) * Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y));
const wholeView = () => ({ x: 0, y: 0, w: innerWidth, h: innerHeight });

/** The part of `r` that is on screen: nothing else can be captured. */
function clipped(r) {
  const x = Math.max(r.x, 0), y = Math.max(r.y, 0);
  return { x, y, w: Math.min(r.x + r.w, innerWidth) - x, h: Math.min(r.y + r.h, innerHeight) - y };
}

/** The parts of the page that a capture draws. A capture lying in the chat is not one of them. */
const scenes = () => $$("[data-scene]").filter((node) => !node.closest(".shot") && node.checkVisibility());

/* ---------- What is under the pointer ---------- */

const parts = "[data-thing], h1, h2, h3, p, li, dt, dd, figcaption, button, summary, a, img, kbd";
const kinds = { text: "Text", image: "Image", button: "Button", card: "Card", group: "Group", window: "Window" };

function kindOf(node) {
  if (node.dataset.thing) return node.dataset.thing;
  if (node.matches("img")) return "image";
  if (node.matches("button, summary, kbd, a.btn")) return "button";
  return "text";
}

/** Writing is as wide as its words, not as the block it stands in. */
export function rectOf(node, kind) {
  if (kind !== "text") return clipped(boxOf(node));
  const range = document.createRange();
  range.selectNodeContents(node);
  return clipped(grow(boxOf(range), 6));
}

/** What the pointer could mean at `p`, smallest first and each noticeably larger than the one before, up to the window. */
export function levelsAt(p) {
  const found = [];
  for (const node of document.elementsFromPoint(p.x, p.y)) {
    if (!node.matches(parts) || !node.closest("[data-scene]") || node.closest(".shot, [data-plain]")) continue;
    const kind = kindOf(node);
    const rect = rectOf(node, kind);
    if (rect.w > 8 && rect.h > 8 && inside(p, rect)) found.push({ rect, kind, node });
  }
  return [...found, { rect: wholeView(), kind: "window" }]
    .sort((a, b) => area(a.rect) - area(b.rect))
    .reduce((all, thing) => (all.length && area(thing.rect) < area(all.at(-1).rect) * 1.25 ? all : [...all, thing]), []);
}

/** The thing a drag has gone roughly round, with the same margin on every side, if it is near one. */
function fitted(r) {
  for (const { rect: thing } of levelsAt(middle(r))) {
    const gaps = [thing.x - r.x, thing.y - r.y, r.x + r.w - thing.x - thing.w, r.y + r.h - thing.y - thing.h];
    const margin = gaps.reduce((sum, gap) => sum + gap, 0) / 4;
    if (gaps.every((gap) => Math.abs(gap - margin) <= 14) && margin > -8 && margin < 40) return grow(thing, margin < 6 ? 0 : Math.round(margin));
  }
  return null;
}

/** The named thing that a capture of `rect` is mostly of. */
export function subjectOf(rect) {
  const named = $$("[data-title]").filter((node) => node.closest("[data-scene]") && !node.closest(".shot"));
  return named
    .map((node) => ({ node, box: boxOf(node) }))
    .filter(({ box }) => overlap(rect, box) > area(box) * 0.6 && overlap(rect, box) > area(rect) * 0.2)
    .sort((a, b) => area(b.box) - area(a.box))[0]?.node;
}

/* ---------- The picture itself ---------- */

/** Settles a copy of part of the page: nothing in it can be found, focused or still be waiting to appear. */
function settle(copy) {
  for (const node of [copy, ...copy.querySelectorAll("*")]) {
    for (const name of ["id", "name", "loading", "tabindex", "data-scene", "controls"]) node.removeAttribute(name);
    node.classList.remove("pre", "in");
  }
  copy.inert = true;
  return copy;
}

/** A drawing of what is on screen now inside `rect`. Each call of what it returns makes it again. */
export function shotOf(rect) {
  const frozen = scenes().map((scene) => ({ scene, box: boxOf(scene) })).filter(({ box }) => overlap(box, rect) > 0).map(({ scene, box }) => {
    // The copy's styles are the section's own, at the size it has now.
    return place(settle(scene.cloneNode(true)), {
      position: "absolute", inset: "auto", margin: 0, translate: "none", transition: "none",
      left: box.x - rect.x, top: box.y - rect.y, width: box.w, height: box.h, "min-height": 0,
    });
  });
  return () => place(el("div", "shot", ...frozen.map((copy) => copy.cloneNode(true))), { width: rect.w, height: rect.h });
}

/** The photo's subject inside `rect`, when it is most of the picture and neither a speck nor all of it. */
export function cutoutIn(rect) {
  for (const node of $$("[data-cut]")) {
    if (node.closest(".shot") || !node.closest("[data-scene]") || !node.checkVisibility()) continue;
    const photo = boxOf(node);
    const [left, top, right, bottom] = node.dataset.at.split(" ").map(Number);
    const subject = { x: photo.x + left * photo.w, y: photo.y + top * photo.h, w: (right - left) * photo.w, h: (bottom - top) * photo.h };
    const share = overlap(rect, subject) / area(rect);
    if (overlap(rect, photo) >= area(rect) * 0.5 && overlap(rect, subject) >= area(subject) * 0.9 && share >= 0.04 && share <= 0.85) return { ...subject, src: node.dataset.cut };
  }
}

/** The lines of writing inside `rect`, in reading order. */
export function linesIn(rect) {
  const lines = [];
  const range = document.createRange();
  const near = (a, b) => Math.abs(middle(a).y - middle(b).y) < Math.min(a.h, b.h) / 2;
  for (const scene of scenes()) {
    const walk = document.createTreeWalker(scene, NodeFilter.SHOW_TEXT);
    for (let node; (node = walk.nextNode()); ) {
      if (!node.data.trim() || node.parentElement.closest(".shot, .sr-only") || !node.parentElement.checkVisibility({ opacityProperty: true, visibilityProperty: true })) continue;
      range.selectNodeContents(node);
      for (const r of range.getClientRects()) {
        const line = { x: r.left, y: r.top, w: r.width, h: r.height };
        if (line.w < 2 || !contains(rect, line)) continue;
        const before = lines.find((other) => near(other, line) && Math.abs(line.x - other.x - other.w) < Math.min(other.h, line.h));
        if (before) Object.assign(before, span({ x: before.x, y: Math.min(before.y, line.y) }, { x: line.x + line.w, y: Math.max(before.y + before.h, line.y + line.h) }));
        else lines.push(line);
      }
    }
  }
  return lines.sort((a, b) => (near(a, b) ? a.x - b.x : a.y - b.y)).slice(0, 24);
}

/* ---------- The frozen screen ---------- */

export class Picker {
  /** `take(rect, thing, hand)` gets what was picked; `cancel` is told when nothing was. */
  constructor(root, { take, cancel }) {
    Object.assign(this, { root, take, cancel, levels: [], level: 0, at: middle(wholeView()) });
    this.picked = root.querySelector("[data-picked]");
    this.frame = root.querySelector("[data-frame]");
    this.badge = root.querySelector("[data-badge]");
    root.addEventListener("pointermove", (event) => this.dragging === undefined && this.aim({ x: event.clientX, y: event.clientY }));
    root.addEventListener("pointerdown", (event) => this.press(event));
    root.addEventListener("wheel", (event) => {
      event.preventDefault();
      // One step for each flick, not for each of the many events in it.
      if (Math.abs(event.deltaY) < 4 || event.timeStamp - (this.stepped ?? 0) < 160) return;
      this.stepped = event.timeStamp;
      this.bump(event.deltaY < 0 ? 1 : -1);
    }, { passive: false });
    root.addEventListener("touchmove", (event) => event.preventDefault(), { passive: false });
    this.keys = (event) => {
      const act = { Escape: () => this.close(true), ArrowUp: () => this.bump(1), ArrowDown: () => this.bump(-1), Enter: () => this.takeLit() }[event.key];
      if (!act || (event.key === "Enter" && event.target.closest?.("[data-bar]"))) return;
      event.preventDefault();
      act();
    };
    for (const button of root.querySelectorAll("[data-act]")) {
      button.addEventListener("click", () => {
        if (button.dataset.act === "cancel") this.close(true);
        if (button.dataset.act === "screen") this.done(wholeView());
      });
    }
  }

  /** Freezes the page. In the page's own `show` the visitor can still scroll and click through it. */
  open({ show = false, from } = {}) {
    if (this.on) this.close();
    this.on = true;
    this.back = document.activeElement;
    this.root.hidden = false;
    this.root.classList.toggle("show", show);
    this.levels = [];
    this.light(null, from ?? this.at);
    if (show) return;
    addEventListener("keydown", this.keys);
    this.root.querySelector("[data-bar]").focus({ preventScroll: true });
  }

  close(byHand = false) {
    if (!this.on) return;
    this.on = false;
    this.dragging = undefined;
    this.root.hidden = true;
    removeEventListener("keydown", this.keys);
    if (byHand) {
      this.back?.focus?.({ preventScroll: true });
      this.cancel?.();
    }
  }

  aim(p) {
    this.at = p;
    const levels = levelsAt(p);
    if (levels[0].node !== this.levels[0]?.node) this.level = 0;
    this.levels = levels;
    this.level = Math.min(this.level, levels.length - 1);
    this.light(levels[this.level]);
  }

  bump(by) {
    const level = Math.min(Math.max(this.level + by, 0), this.levels.length - 1);
    if (level === this.level) return;
    this.level = level;
    this.light(this.levels[level]);
  }

  /** The screen dims round what a click would take, a frame glides to it and a label says what it is. */
  light(thing, from = this.at) {
    const r = thing?.rect ?? { ...from, w: 0, h: 0 };
    this.picked.className = "picked glide";
    place(this.picked, { translate: `${r.x}px ${r.y}px`, width: r.w, height: r.h, "border-radius": thing ? 7 : 0 });
    this.frame.hidden = this.badge.hidden = !thing;
    if (!thing) return;
    const edge = thing.kind === "window" ? -3 : 2; // Round the whole view the frame goes inside it.
    place(this.frame, { left: r.x - edge, top: r.y - edge, width: r.w + edge * 2, height: r.h + edge * 2 });
    this.label(r, icon("kind-" + thing.kind), el("b", "", kinds[thing.kind]), this.levels.length > 1 ? el("small", "", "↑↓") : null);
  }

  label(r, ...content) {
    this.badge.replaceChildren(...content.filter(Boolean));
    this.badge.hidden = false;
    // Below it, or above where the screen ends, or else inside. The bar along the bottom is in the way.
    const top = r.y + r.h + 36 < innerHeight - 100 ? r.y + r.h + 11 : r.y - 38 > 4 ? r.y - 36 : Math.max(r.y, 70) + 14;
    place(this.badge, { left: Math.min(Math.max(r.x + r.w / 2, 70), innerWidth - 70), top });
  }

  /** A drag, set where it is, or on the clean fit it has come near. */
  draw(raw, loose) {
    const fit = loose ? null : fitted(raw);
    const r = fit ?? raw;
    this.frame.hidden = true;
    this.picked.className = "picked on" + (fit ? " glide fit" : "");
    place(this.picked, { translate: `${r.x}px ${r.y}px`, width: r.w, height: r.h, "border-radius": 0 });
    this.label(r, `${Math.round(r.w)} × ${Math.round(r.h)}`);
    return r;
  }

  /** A press takes what is lit, or, once the pointer has moved, draws an area. */
  press(event) {
    if (event.button !== 0 || event.target.closest("[data-bar]")) return;
    event.preventDefault();
    const start = { x: event.clientX, y: event.clientY };
    this.aim(start);
    this.dragging = null;
    const moved = (move) => {
      const p = { x: move.clientX, y: move.clientY };
      if (!this.dragging && Math.hypot(p.x - start.x, p.y - start.y) < 6) return; // A slip of the hand is still a click.
      this.at = p;
      this.dragging = this.draw(span(start, p), move.metaKey || move.ctrlKey);
    };
    const ended = (end) => {
      this.root.removeEventListener("pointermove", moved);
      this.root.removeEventListener("pointerup", ended);
      this.root.removeEventListener("pointercancel", ended);
      const drawn = this.dragging;
      this.dragging = undefined;
      if (!this.on) return;
      if (end.type === "pointercancel") this.close(true);
      else if (drawn && drawn.w > 8 && drawn.h > 8) this.done(drawn);
      else this.takeLit();
    };
    this.root.setPointerCapture(event.pointerId);
    this.root.addEventListener("pointermove", moved);
    this.root.addEventListener("pointerup", ended);
    this.root.addEventListener("pointercancel", ended);
  }

  takeLit() {
    const thing = this.levels[this.level];
    if (thing) this.done(thing.rect, thing);
  }

  done(rect, thing) {
    this.take(rect, thing, this.at);
  }
}
