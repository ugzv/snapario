// The Snapario shelf, drawn and behaving as the app's does, and the few helpers every script here uses.

export const $ = (selector, root = document) => root.querySelector(selector);
export const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
export const still = matchMedia("(prefers-reduced-motion: reduce)").matches;

export function el(tag, className, ...children) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  node.append(...children.filter((child) => child != null));
  return node;
}

export function icon(name) {
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  const use = document.createElementNS("http://www.w3.org/2000/svg", "use");
  svg.setAttribute("class", "ico");
  use.setAttribute("href", "#i-" + name);
  svg.append(use);
  return svg;
}

/** Sets several style properties. The page's policy refuses `style` attributes, not this. */
export function place(node, styles) {
  for (const [name, value] of Object.entries(styles)) {
    node.style.setProperty(name, typeof value === "number" && name !== "opacity" && name !== "scale" ? value + "px" : value);
  }
  return node;
}

// The thumbnail rows, as `Cells` and `SetRow` size them in the app.
const clampAspect = (aspect) => Math.min(Math.max(aspect, 0.6), 2.4);

function rowCounts(aspects, rows) {
  const rowCount = Math.max(1, Math.min(rows, aspects.length));
  const counts = [];
  let index = 0;
  let remaining = aspects.reduce((sum, a) => sum + a, 0);
  for (let row = 0; row < rowCount; row++) {
    const rowsLeft = rowCount - row;
    if (rowsLeft === 1) {
      counts.push(aspects.length - index);
      break;
    }
    const goal = remaining / rowsLeft;
    const first = index;
    let sum = 0;
    while (index < aspects.length - (rowsLeft - 1)) {
      const next = aspects[index];
      if (index > first && Math.abs(sum + next - goal) > Math.abs(sum - goal)) break;
      sum += next;
      index++;
    }
    counts.push(index - first);
    remaining -= sum;
  }
  return counts;
}

function justify(items, width, maxHeight, spacing) {
  const aspects = items.map((item) => clampAspect(item.w / item.h));
  const rows = items.length <= 3 ? 1 : items.length <= 6 ? 2 : items.length <= 9 ? 3 : Math.ceil(items.length / 4);
  const frames = [];
  let first = 0;
  let y = 0;
  for (const count of rowCounts(aspects, rows)) {
    const row = aspects.slice(first, first + count);
    const room = width - spacing * (count - 1);
    const height = Math.min(room / row.reduce((sum, a) => sum + a, 0), maxHeight);
    let widths = row.map((a) => a * height);
    const used = widths.reduce((sum, w) => sum + w, 0);
    if (room > used && room - used <= room * 0.15) widths = widths.map((w) => (w * room) / used);
    let x = 0;
    for (const w of widths) {
      frames.push({ x, y, w, h: height });
      x += w + spacing;
    }
    y += height + spacing;
    first += count;
  }
  return { frames, height: y - spacing };
}

/** Draws `node`, `w` by `h`, over a box: filled, from the top left. */
export function cover(node, w, h, boxWidth, boxHeight) {
  const scale = Math.max(boxWidth / w, boxHeight / h);
  node.style.transform = `scale(${scale})`;
}

let ids = 0;
/** What is on the shelf: `{ title, origin, icon, w, h, node(), says }`. `node` draws it, `w` by `h`. */
export const newItem = (item) => ({ id: ++ids, used: false, ...item });

const stripHeight = 66;

export class Shelf {
  /** `on` answers the buttons: `hide`, `capture`, `record`, `more`, `press` (a pointer goes down on a picture) and `send`. */
  constructor(root, { tallest = 176, strip = false, on = {} } = {}) {
    Object.assign(this, { root, tallest, strip, on, sets: [] });
    this.render();
  }

  get items() {
    return this.sets.flatMap((set) => set.items);
  }

  /** Puts a fresh capture first, with the others from the same place and time. */
  add(item) {
    let set = this.sets.find((other) => other.origin === item.origin && other.when === (item.when ?? "now"));
    if (set) this.sets.splice(this.sets.indexOf(set), 1);
    else set = { origin: item.origin, icon: item.icon, items: [], when: item.when ?? "now" };
    set.items.unshift(item);
    this.sets.unshift(set);
    this.render();
  }

  remove(id) {
    for (const set of this.sets) set.items = set.items.filter((item) => item.id !== id);
    this.sets = this.sets.filter((set) => set.items.length);
    this.render();
  }

  cell(id) {
    return $(`[data-item="${id}"]`, this.root);
  }

  say(text) {
    clearTimeout(this.quiet);
    this.toast = text;
    this.quiet = setTimeout(() => {
      this.toast = "";
      this.render();
    }, 2600);
    this.render();
  }

  button(label, name, act, className = "shelf-btn") {
    const button = el("button", className, icon(name));
    button.type = "button";
    button.title = label;
    button.setAttribute("aria-label", label);
    button.addEventListener("click", (event) => {
      event.stopPropagation();
      act(event);
    });
    return button;
  }

  /** As tall as pictures get here: less in a short window, so none is cut off and the next set shows. */
  get room() {
    const most = parseFloat(getComputedStyle(this.root.querySelector(".shelf-list") ?? this.root).maxHeight);
    const below = (this.sets.length - 1) * ((this.root.offsetWidth - 42) / 3 + 48); // Sets of three square pictures.
    return Math.min(this.tallest, Math.max(most - 44 - below, 90) || this.tallest);
  }

  /** One thumbnail, with the controls the app draws on it while pointed at. */
  thumbnail(item, frame) {
    const cell = el("div", "cell" + (item.arriving ? " arriving" : ""));
    cell.dataset.item = item.id;
    cell.tabIndex = 0;
    cell.setAttribute("role", "button");
    cell.setAttribute("aria-label", `${item.title}. Press Enter to send it to Sam.`);
    place(cell, { left: frame.x, top: frame.y, width: frame.w, height: frame.h });
    // Drawn once and then moved from cell to cell, so nothing blinks.
    item.face ??= item.node();
    cover(item.face, item.w, item.h, frame.w, frame.h);
    cell.append(el("div", "cell-face", item.face));
    if (!this.strip) cell.append(el("div", "glass-bar", this.button("Remove from Shelf", "x", () => this.remove(item.id), "")));
    if (item.used) {
      // As in the app: the mark names the app the picture went to, and pops in as it lands.
      const app = el("img");
      Object.assign(app, { src: "/assets/icons/whatsapp.png", alt: "" });
      cell.append(el("span", "used-mark" + (item.justUsed ? " fresh" : ""), icon("check"), app, frame.w > 110 ? "WhatsApp" : null));
      item.justUsed = false;
    }
    cell.addEventListener("pointerdown", (event) => !event.target.closest("button") && this.on.press?.(item, cell, event));
    // A click or a tap sends it too. A drag that ends over the cell is not a click.
    cell.addEventListener("click", () => {
      if (cell.dataset.dragged) delete cell.dataset.dragged;
      else this.on.send?.(item);
    });
    cell.addEventListener("keydown", (event) => {
      if (event.target !== cell || (event.key !== "Enter" && event.key !== " ")) return;
      event.preventDefault();
      this.on.send?.(item);
    });
    return cell;
  }

  row(set) {
    const { items } = set;
    const row = el("div", "set",
      el("div", "set-head", el("i", "src " + set.icon), el("b", "", items.length > 1 ? `${items.length} screenshots` : items[0].title),
        el("span", "origin", `· ${set.origin}`), el("span", "", `· ${set.when}`)));
    // The list less its padding, less the row's.
    const { frames, height } = justify(items, (this.root.offsetWidth || 300) - 32, this.room, 5);
    const cells = el("div", "cells", ...items.map((item, i) => this.thumbnail(item, frames[i])));
    place(cells, { height });
    row.append(cells);
    return row;
  }

  /** On a narrow screen: one line of pictures, the newest first. */
  renderStrip() {
    let x = 0;
    const cells = this.items.map((item) => {
      const w = Math.round(clampAspect(item.w / item.h) * stripHeight);
      const cell = this.thumbnail(item, { x, y: 0, w, h: stripHeight });
      x += w + 8;
      return cell;
    });
    this.root.replaceChildren(el("div", "shelf-strip", place(el("div", "cells", ...cells), { width: Math.max(x - 8, 0) }), this.button("Hide Shelf", "x", () => this.on.hide?.())));
  }

  render() {
    if (this.strip) return this.renderStrip();
    const list = el("div", "shelf-list", ...this.sets.map((set) => this.row(set)));
    if (!this.sets.length) list.append(el("p", "shelf-toast", "Your next screenshot lands here."));
    this.root.replaceChildren(
      el("div", "shelf-head", this.button("Hide Shelf", "x", () => this.on.hide?.()), el("span", "spacer"),
        this.button("Screenshot", "camera", () => this.on.capture?.()),
        this.button("Record Video", "video", () => this.on.record?.()), this.button("More", "more", () => this.on.more?.())),
      list,
      el("div", "shelf-pad"), this.toast ? el("p", "shelf-toast", this.toast) : "",
    );
    // As in the app: the site is named only when that leaves the title whole.
    for (const title of this.root.querySelectorAll(".set-head b")) if (title.scrollWidth > title.clientWidth) $(".origin", title.parentNode).remove();
  }
}
