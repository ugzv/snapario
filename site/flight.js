// The flight of a capture from the page to the shelf, as the app's `FlightCard` flies it: off the
// page, showing what was found in it, over in an arc and set down into its cell.
import { el, place, cover } from "./shelf.js";

export const boxOf = (node) => {
  const { left, top, width, height } = node.getBoundingClientRect();
  return { x: left, y: top, w: width, h: height };
};
export const middle = (r) => ({ x: r.x + r.w / 2, y: r.y + r.h / 2 });
export const grow = (r, by) => ({ x: r.x - by, y: r.y - by, w: r.w + by * 2, h: r.h + by * 2 });
export const area = (r) => r.w * r.h;
export const span = (a, b) => ({ x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(a.x - b.x), h: Math.abs(a.y - b.y) });
export const inside = (p, r) => p.x >= r.x && p.x <= r.x + r.w && p.y >= r.y && p.y <= r.y + r.h;
export const mix = (a, b, t) => Object.fromEntries(Object.keys(b).map((key) => [key, a[key] + (b[key] - a[key]) * t]));
export const sleep = (ms) => new Promise((done) => setTimeout(done, ms));

export function bezier(x1, y1, x2, y2) {
  const sample = (a, b, t) => ((1 - 3 * b + 3 * a) * t + (3 * b - 6 * a)) * t * t + 3 * a * t;
  return (x) => {
    let low = 0, high = 1, t = x;
    for (let i = 0; i < 24; i++) {
      if (sample(x1, x2, t) < x) low = t;
      else high = t;
      t = (low + high) / 2;
    }
    return sample(y1, y2, t);
  };
}

/** Calls `step` with 0 to 1 over `ms`. */
export function tween(ms, step, ease = bezier(0.42, 0, 0.58, 1)) {
  return new Promise((done) => {
    const start = performance.now();
    const frame = (now) => {
      const t = Math.min(Math.max((now - start) / ms, 0), 1);
      step(t === 1 ? 1 : ease(t));
      if (t < 1) requestAnimationFrame(frame);
      else done();
    };
    requestAnimationFrame(frame);
  });
}

const carried = bezier(0.45, 0, 0.2, 1);
const straight = bezier(0.3, 0, 0.2, 1);
const weighty = bezier(0.55, 0, 0.2, 1);
const springs = {
  light: (t) => (t === 1 ? 1 : 1 - Math.exp(-5 * t) * Math.cos(9.5 * t)),
  normal: (t) => (t === 1 ? 1 : 1 - Math.exp(-6.5 * t) * Math.cos(8 * t)),
  heavy: (t) => (t === 1 ? 1 : 1 - Math.exp(-8 * t) * Math.cos(5 * t)),
};

/** Captures this close together are one run: the first gets the whole flight, the next less, the rest least. */
const pace = { last: -Infinity, run: 0 };
function calmNext() {
  const now = performance.now();
  pace.run = now - pace.last < 9000 ? pace.run + 1 : 1;
  pace.last = now;
  return pace.run === 1 ? "full" : pace.run === 2 ? "short" : "slide";
}

/** A button hops, a window glides. */
const weightOf = (r) => (area(r) <= 160 * 160 ? "light" : area(r) >= innerWidth * innerHeight * 0.4 ? "heavy" : "normal");

/** Milliseconds from lift-off to the cell. */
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

/**
 * Flies `item`, taken from `rect` by a hand at `hand`, over `sky`. `land` puts it on the shelf and
 * gives its cell. `subject` is a photo's subject, `{ src, x, y, w, h }`, and `lines` the writing in
 * it: the first of them there is what shows on the way, or else a ring of colour.
 */
export async function fly(sky, item, rect, { hand, subject, lines = [], land }) {
  const calm = calmNext();
  const weight = weightOf(rect);
  const held = calm === "full";
  const beat = subject ? "subject" : lines.length > 1 ? "reading" : "ring";
  const face = item.node();
  const card = el("div", "card-fly", face);
  if (held && beat === "ring") {
    // Light runs over it from the corner the pointer is at.
    const right = hand.x > rect.x + rect.w / 2, low = hand.y > rect.y + rect.h / 2;
    const light = el("i", "shine");
    light.style.setProperty("--way", `to ${low ? "bottom" : "top"} ${right ? "right" : "left"}`);
    card.append(light);
    const off = `${right ? 0 : 100}% ${low ? 0 : 100}%`, on = `${right ? 100 : 0}% ${low ? 100 : 0}%`;
    light.animate([{ backgroundPosition: off }, { backgroundPosition: on }], { duration: 460, easing: "cubic-bezier(0.3, 0.1, 0.4, 1)", fill: "forwards" }).finished.then(() => light.remove());
  }
  // A ring of colour turns round it while it is held up, and lets go as it leaves.
  const ring = el("i", "aura");
  // A photo's subject, off the card so it can step beyond its edge.
  const stand = el("div", "subject-stand");
  const lifted = el("div", "subject-lift", stand);
  sky.append(ring, card, lifted);
  const look = (l) => {
    const transform = `rotate(${l.lean || 0}rad) scale(${l.sx ?? 1}, ${l.sy ?? 1})`;
    place(card, {
      left: l.x, top: l.y, width: l.w, height: l.h, "border-radius": l.corner,
      "box-shadow": `0 0 0 ${l.edge}px #fff, 0 ${l.drop}px ${l.blur}px rgb(${60 * l.glow} ${20 * l.glow} ${8 * l.glow} / ${l.shade})`,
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
  look(flat);

  const riders = []; // What the beat put on the picture, which is gone as it lands.
  if (held && beat === "reading") {
    // A highlighter runs along each line in reading order, as fast as the light crosses a picture.
    const step = Math.min(60, 260 / lines.length);
    lines.forEach((line, i) => {
      const pad = Math.max(1, line.h * 0.04);
      const bar = place(el("i", "highlight"), {
        left: line.x - rect.x - 2 * unit, top: line.y - rect.y - pad, width: line.w + 4 * unit, height: line.h + pad * 2,
        "border-radius": Math.min(3 * unit, line.h / 4),
      });
      face.append(bar);
      riders.push(bar);
      bar.animate([{ scale: "0 1" }, { scale: "1 1" }], { duration: 160, delay: i * step, easing: "ease-out", fill: "backwards" });
    });
  }
  let sticker;
  if (held && beat === "subject") {
    // The subject steps off with a white edge as the rest dims.
    const veil = el("i", "veil");
    face.append(veil);
    riders.push(veil);
    veil.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 200 });
    sticker = place(el("img"), {
      left: subject.x - rect.x, top: subject.y - rect.y, width: subject.w, height: subject.h,
      filter: `drop-shadow(0 0 ${1.2 * unit}px #fff) drop-shadow(0 0 ${0.8 * unit}px #fff) drop-shadow(0 ${6 * unit}px ${8 * unit}px rgb(0 0 0 / 0.4))`,
    });
    Object.assign(sticker, { src: subject.src, alt: "" });
    await sticker.decode().catch(() => {});
    stand.append(sticker);
    sticker.animate([{ transform: "none" }, { transform: `translateY(${-18 * unit}px) scale(1.07)` }], { duration: 300, easing: "cubic-bezier(0.34, 1.5, 0.64, 1)", fill: "forwards" });
  }
  await tween(420, (t) => look(mix(flat, up, t)), springs[weight]);

  const target = boxOf(await land());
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
  }, calm === "slide" ? straight : weight === "heavy" ? weighty : carried);

  // Pressed into its place with a ripple round the cell: a small thing squashes, a big one
  // settles without a bounce. One that slid in late in a run just stops.
  if (calm !== "slide") {
    const { x, y, w: width, h: height } = grow(target, weight === "heavy" ? 13 : 9);
    const ripple = place(el("div", "ripple"), { left: x, top: y, width, height });
    sky.append(ripple);
    ripple.animate([{ opacity: 0 }, { opacity: 1 }, { opacity: 0 }], { duration: 440 }).finished.then(() => ripple.remove());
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
    }, (t) => t);
  }
  for (const node of [ring, card, lifted]) node.remove();
}
