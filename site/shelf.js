// The Snapario shelf, drawn and behaving as the app's does. The demo Mac and the story both use it.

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

/** A fresh copy of one of the page's pictures: a template, or the one playing in the video. */
export const picture = (name) =>
  ($(`template[data-pic="${name}"]`)?.content.firstElementChild || $(`[data-source="${name}"]`)).cloneNode(true);

/** Numbered boxes and spots, as the app draws them on a picture, each with its note beside it. */
export function markNodes(marks, origin = { x: 0, y: 0 }, numbered = true) {
  return marks.flatMap((mark, index) => {
    const x = mark.x - origin.x;
    const y = mark.y - origin.y;
    const box = mark.w > 4 && mark.h > 4;
    const at = { left: box ? x - 7 : x, top: box ? y - 7 : y };
    const parts = [];
    if (box) parts.push(place(el("div", "mark-box"), { left: x, top: y, width: mark.w, height: mark.h }));
    if (numbered) parts.push(place(el("span", "mark-num", String(index + 1)), at));
    else if (!box) parts.push(place(el("span", "mark-num"), { ...at, scale: "0.6" }));
    if (mark.note) parts.push(place(el("span", "mark-note", mark.note), { left: at.left + 14, top: at.top - 11 }));
    return parts;
  });
}

// The thumbnail rows, as `Framing` and `SetRow` size them in the app.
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
export const newItem = (item) => ({ id: ++ids, hidden: false, used: false, ...item });

export class Shelf {
  /**
   * `sets` are shelf rows, newest first: `{ id, origin, age, icon, title, items }`.
   * An item is `{ id, project, w, h, node() }`; `earlier` are older files, listed by name
   * below the sets.
   */
  constructor(root, { sets, earlier = [], width = 328, on = {} }) {
    this.root = root;
    this.initial = { sets, earlier };
    this.width = width;
    this.on = on;
    this.reset();
  }

  reset() {
    this.sets = this.initial.sets.map((set) => ({ ...set, items: set.items.map((item) => ({ ...item })) }));
    this.earlier = this.initial.earlier.map((item) => ({ ...item }));
    this.project = null;
    this.query = null; // What is being searched for, or null while not searching.
    this.toast = "";
    this.selected = []; // What was ⌘-clicked, in that order.
    clearTimeout(this.toastTimer);
    this.render();
  }

  get items() {
    return [...this.sets.flatMap((set) => set.items), ...this.earlier];
  }

  say(text) {
    this.toast = text;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => {
      this.toast = "";
      this.render();
    }, 2200);
    this.render();
  }

  /** The visitor changed what is listed: it eases in rather than jumping. */
  show() {
    this.render();
    if (!still) $(".shelf-list", this.root).animate([{ opacity: 0, translate: "0 8px" }, { opacity: 1, translate: "0 0" }], { duration: 260, easing: "ease-out" });
  }

  /** Puts a fresh capture first, in the set from the same place. */
  add(item, origin, sourceIcon) {
    let set = this.sets.find((candidate) => candidate.origin === origin && candidate.age === "now");
    if (!set) {
      set = { id: "set" + ++ids, origin, age: "now", icon: sourceIcon, items: [] };
      this.sets.unshift(set);
    }
    set.items.unshift(item);
    this.project = null;
    this.render();
  }

  remove(id) {
    for (const set of this.sets) set.items = set.items.filter((item) => item.id !== id);
    this.sets = this.sets.filter((set) => set.items.length);
    this.earlier = this.earlier.filter((item) => item.id !== id);
    this.render();
  }

  /** ⌘-click: adds an item to the selection, or takes it out again. */
  toggle(id) {
    this.selected = this.selected.includes(id) ? this.selected.filter((other) => other !== id) : [...this.selected, id];
    this.render();
  }

  /** Keeps what is selected together, as one set on top. */
  group(items) {
    for (const item of items) this.remove(item.id);
    this.sets.unshift({ id: "set" + ++ids, origin: "", age: "now", icon: "stack", items });
    this.selected = [];
    this.show();
  }

  cell(id) {
    return this.root.querySelector(`[data-item="${id}"]`);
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

  header() {
    const head = el("div", "shelf-head", this.button("Hide Shelf", "x", () => this.on.hide?.()), el("span", "spacer"));
    head.append(
      this.button("Search", "search", () => this.search(this.query === null ? "" : null)),
      this.button("Screenshot (⌘3)", "camera", () => this.on.capture?.()),
      this.button("Record Video (⌘4)", "video", () => this.on.record?.()),
      this.button("More", "more", () => this.on.more?.()),
    );
    return head;
  }

  search(query) {
    this.query = query;
    this.show();
    $(".shelf-search input", this.root)?.focus({ preventScroll: true });
  }

  /** The field stays the same one while the list under it changes, so typing is not interrupted. */
  searchBar() {
    if (this.query === null) return null;
    if (!this.searching) {
      const field = el("input");
      field.type = "text";
      field.placeholder = "Search files and screenshot text";
      field.autocomplete = "off";
      field.spellcheck = false;
      field.setAttribute("aria-label", field.placeholder);
      field.addEventListener("input", () => {
        this.query = field.value;
        this.render();
        field.focus({ preventScroll: true });
      });
      field.addEventListener("keydown", (event) => {
        event.stopPropagation();
        if (event.key === "Escape") this.search(null);
      });
      this.searching = el("div", "shelf-search", field, this.button("Close Search", "x", () => this.search(null), ""));
    }
    const field = $("input", this.searching);
    if (field.value !== this.query) field.value = this.query;
    return this.searching;
  }

  /** Finds a word in an item's name, where it is from or what its picture says. */
  matches(item, origin = "") {
    const words = (this.query ?? "").trim().toLowerCase();
    return !words || [item.label, item.title, item.detail, item.words, origin].join(" ").toLowerCase().includes(words);
  }

  projectBar() {
    const counts = new Map();
    for (const item of this.items) if (item.project) counts.set(item.project, (counts.get(item.project) || 0) + 1);
    if (!counts.has(this.project)) this.project = null;
    const bar = el("div", "shelf-projects");
    for (const [name, count] of counts) {
      const chosen = this.project === name;
      const chip = el("button", "project", name, chosen ? icon("x") : el("small", "", String(count)));
      chip.type = "button";
      chip.setAttribute("aria-pressed", String(chosen));
      chip.title = chosen ? "Show all projects" : "Show only " + name;
      chip.addEventListener("click", () => {
        this.project = chosen ? null : name;
        this.show();
      });
      bar.append(chip);
    }
    return bar;
  }

  /** One thumbnail, with the controls the app draws on it while pointed at. */
  thumbnail(item, frame) {
    const cell = el("div", "cell" + (item.arriving ? " arriving" : "") + (this.selected.includes(item.id) ? " picked-out" : ""));
    cell.dataset.item = item.id;
    cell.tabIndex = 0;
    cell.setAttribute("role", "button");
    cell.setAttribute("aria-label", item.label + (this.on.send ? ". Press Enter to send it." : ""));
    place(cell, { left: frame.x, top: frame.y, width: frame.w, height: frame.h });
    const face = el("div", "cell-face");
    const node = item.node();
    cover(node, item.w, item.h, frame.w, frame.h);
    if (item.hidden) for (const secret of $$(".pic-signup i, .pic-notify span", node)) secret.classList.add("hidden-detail");
    face.append(node);
    cell.append(face);

    const remove = this.button("Remove from Shelf", "x", () => this.remove(item.id), "");
    if (frame.h >= 56) cell.append(el("div", "glass-bar corner", remove));
    const actions = [];
    if (item.area && this.on.notes) actions.push(this.button("Add Notes", "pencil", () => this.on.notes(item), ""));
    actions.push(
      this.button(item.hidden ? "Show Private Details" : "Hide Private Details", "eye-off", () => {
        if (!item.secrets) return this.say("No private details detected.");
        item.hidden = !item.hidden;
        this.render();
      }, item.secrets ? "" : "dimmed"),
    );
    if (item.area && this.on.again) actions.push(this.button("Capture Again", "again", () => this.on.again(item), ""));
    if (frame.h < 56) actions.push(remove);
    if (frame.w >= actions.length * 26 + 6) cell.append(el("div", "glass-bar along", ...actions));
    if (item.hidden) cell.append(el("span", "corner-mark", icon("eye-off")));
    if (item.used) cell.append(el("span", "corner-mark used", icon("check"), "Used"));

    // Only a shelf that can copy several lets them be selected.
    const use = (event) => (this.on.copy && (event.metaKey || event.ctrlKey) ? this.toggle(item.id) : this.on.send?.(item));
    if (this.on.press) cell.addEventListener("pointerdown", (event) => this.on.press(item, cell, event));
    // A click or a tap sends it too. A drag that ends over the cell is not a click.
    cell.addEventListener("click", (event) => {
      if (event.target.closest("button")) return;
      if (cell.dataset.dragged) delete cell.dataset.dragged;
      else use(event);
    });
    cell.addEventListener("keydown", (event) => {
      if (event.target === cell && (event.key === "Enter" || event.key === " ")) {
        event.preventDefault();
        use(event);
      }
    });
    return cell;
  }

  row(set, items) {
    const row = el("div", "set" + (items.every((item) => item.used) ? " used" : ""));
    const noun = items.length === 1 ? items[0].title || "Screenshot" : items.length + " screenshots";
    row.append(
      el("div", "set-head", set.icon === "stack" ? icon("stack") : el("i", "src " + set.icon), el("b", "", noun),
        set.origin ? el("span", "", "· " + set.origin) : null, el("span", "", "· " + set.age)),
    );
    // The list less its padding, less the row's.
    const { frames, height } = justify(items, this.width - 32, 176, 5);
    const cells = el("div", "cells");
    place(cells, { height });
    cells.append(...items.map((item, index) => this.thumbnail(item, frames[index])));
    row.append(cells);
    return row;
  }

  fileLine(item) {
    const line = el("div", "file-line", el("i"), el("span", "", item.label, el("small", "", item.detail)));
    line.dataset.item = item.id;
    return line;
  }

  /** The selected pictures in the order they go out, and what can be done with them. */
  selectionBar() {
    const items = this.selected.map((id) => this.items.find((item) => item.id === id)).filter(Boolean);
    if (!items.length) return null;
    const chips = items.map((item) => {
      const face = item.node();
      cover(face, item.w, item.h, 28, 28);
      const chip = el("button", "chip", face);
      chip.type = "button";
      chip.title = "Remove from selection";
      chip.setAttribute("aria-label", `Remove ${item.label} from selection`);
      chip.addEventListener("click", () => this.toggle(item.id));
      return chip;
    });
    const pill = (className, words, act) => {
      const button = el("button", className, words);
      button.type = "button";
      button.addEventListener("click", act);
      return button;
    };
    const bar = el("div", "shelf-picked", this.button("Deselect All", "x", () => {
      this.selected = [];
      this.render();
    }), el("div", "", ...chips));
    if (items.length > 1) {
      bar.append(
        this.button(items.length === 2 ? "Compare or combine pictures" : "Combine pictures", "compare", () => this.on.combine?.()),
        pill("clear", "Group", () => this.group(items)),
      );
    }
    bar.append(pill("clear send", items.length > 1 ? `Copy ${items.length}` : "Copy", () => {
      for (const item of items) item.used = true;
      this.selected = [];
      this.on.copy(items);
    }));
    return bar;
  }

  footer() {
    const foot = el("div", "shelf-foot");
    const clear = el("button", "clear", "Clear Used");
    clear.type = "button";
    clear.addEventListener("click", () => {
      this.earlier = this.earlier.filter((item) => !item.used);
      this.render();
    });
    foot.append(clear);
    return foot;
  }

  render() {
    const scrolled = $(".shelf-list", this.root)?.scrollTop ?? 0;
    const list = el("div", "shelf-list");
    const projects = this.projectBar();
    // The newest sets come first, then older files below them. A project shows all of its own.
    const inView = (item) => !this.project || item.project === this.project;
    for (const set of this.sets) {
      const items = set.items.filter((item) => inView(item) && this.matches(item, set.origin));
      if (items.length) list.append(this.row(set, items));
    }
    const files = this.earlier.filter((item) => inView(item) && this.matches(item));
    if (files.length) list.append(el("div", "set used", ...files.map((item) => this.fileLine(item))));
    if (!list.childElementCount) list.append(el("p", "shelf-toast", this.query ? "No matches" : "No items on this shelf."));

    const parts = [this.header(), this.searchBar(), projects.childElementCount ? projects : null, list, this.selectionBar()];
    if (this.toast) parts.push(el("p", "shelf-toast", this.toast));
    parts.push(this.earlier.some((item) => item.used) && !this.project ? this.footer() : el("div", "shelf-pad"));
    this.root.replaceChildren(...parts.filter(Boolean));
    // Selecting something further down leaves the list where it is.
    if (this.selected.length) list.scrollTop = scrolled;
  }
}

/** The pictures a demo shelf starts with. `youtube` adds two already taken from the video. */
export function sampleShelf({ youtube = false } = {}) {
  const shot = (icon, strip, name, w, h) => {
    const node = () => picture(name);
    return newItem({ icon, strip, title: strip[0], w, h, node, label: strip[0], kind: name, words: node().textContent });
  };
  const at = (app, time) => `${app} · ${time}`;
  const stay = (name, title, time) => shot("stay", [title, "airbnb.com", at("Safari", time)], name, 360, 320);
  const sets = [
    {
      id: "maps", origin: "Maps", age: "6m", icon: "map",
      items: [shot("map", ["Alfama walking route", "", at("Maps", "20:56")], "map", 420, 300)],
    },
    {
      id: "stays", origin: "airbnb.com", age: "22m", icon: "stay",
      items: [stay("flat", "Sunny flat in Alfama", "20:40"), stay("loft", "Loft with a terrace", "20:39")],
    },
  ];
  if (youtube) {
    const strip = ["48 hours in Lisbon - YouTube", "youtube.com/watch", at("Safari", "21:02")];
    sets.unshift({
      id: "youtube", origin: "youtube.com", age: "now", icon: "yt",
      items: [shot("yt", strip, "scene", 640, 360), shot("yt", strip, "viewpoint", 640, 360)],
    });
  }
  return {
    sets,
    earlier: [
      newItem({ label: "boarding-pass.pdf", detail: "Downloads · 3h", used: true }),
      newItem({ label: "booking-confirmation.pdf", detail: "Downloads · 5h" }),
    ],
  };
}
