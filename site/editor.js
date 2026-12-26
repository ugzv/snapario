// The picture editor, live: click a detail and say what you mean, point an arrow, make something vanish,
// change the background. It makes a few notes by itself first, then it is the visitor's.
import { $, $$, el, place, still } from "./shelf.js";
import { boxOf, middle, grow, area, span, inside, sleep } from "./flight.js";
import { once } from "./page.js";

const touch = matchMedia("(hover: none) and (pointer: coarse)").matches;
const click = touch ? "Tap" : "Click";
const hints = {
  mark: `${click} anything in the picture.`,
  arrow: `${click} where it should point.`,
  hide: `${click} anything to make it vanish.`,
};
// Each background round the wide picture, and round the upright one on a phone.
const looks = {
  Auto: ["/assets/made/look-goose-adaptive.webp", "/assets/made/look-goose-tall-adaptive.webp"],
  Studio: ["/assets/made/look-goose-studio.webp", "/assets/made/look-goose-tall-studio.webp"],
  Ember: ["/assets/made/look-goose-ember.webp", "/assets/made/look-goose-tall-ember.webp"],
  Tide: ["/assets/made/look-goose-tide.webp", "/assets/made/look-goose-tall-tide.webp"],
  Summit: ["/assets/made/look-goose-summit.webp", "/assets/made/look-goose-tall-summit.webp"],
};
const percent = (share) => `${share * 100}%`;

/** A tapered arrow from `a` to `b`, as the app draws one. */
function arrowPath(a, b) {
  const length = Math.hypot(b.x - a.x, b.y - a.y) || 1;
  const u = { x: (b.x - a.x) / length, y: (b.y - a.y) / length };
  const head = Math.min(26, length * 0.4);
  const at = (along, side) => `${a.x + u.x * along - u.y * side},${a.y + u.y * along + u.x * side}`;
  return `M${at(0, 2)}L${at(length - head, 4.5)}L${at(length - head - 3, 12.5)}L${at(length, 0)}L${at(length - head - 3, -12.5)}L${at(length - head, -4.5)}L${at(0, -2)}Z`;
}

export function startEditor({ done, hurry }) {
  const editor = $("[data-editor]");
  const stage = $("[data-stage]", editor);
  const paper = $("[data-paper]", editor);
  const sayLine = $("[data-editor-say]", editor);
  const undoButton = $("[data-undo]", editor);
  const tools = $$("[data-tool]", editor);
  const layer = el("div", "marks");
  const aim = el("div", "aim-box");
  const choice = el("div", "looks");
  aim.hidden = true;
  stage.append(layer, aim);
  const spots = $$("[data-spot]", paper);
  let tool = "mark";
  let marks = []; // In shares of the stage: `{ x, y, w, h, note }`, or an arrow's `{ x, y, fx, fy, note }`.
  let covers = []; // What has vanished: `{ spot }`, a detail of the picture, or a box drawn anywhere else.
  let editing = null; // The mark whose note is being typed.
  let past = [];
  let touched = false;
  let shown = false; // What is there was put there by the page, not by the visitor.

  const size = () => ({ w: stage.clientWidth, h: stage.clientHeight });
  const shares = (r) => ({ x: r.x / size().w, y: r.y / size().h, w: r.w / size().w, h: r.h / size().h });
  const onStage = (r) => { const base = boxOf(stage); return { ...r, x: r.x - base.x, y: r.y - base.y }; };
  const pointOf = (event) => onStage({ x: event.clientX, y: event.clientY });

  /** What a click means at `p`: the smallest detail of the picture there. */
  function thingAt(p) {
    return things().filter((r) => inside(p, r)).sort((a, b) => area(a) - area(b))[0];
  }

  const things = () => spots.map((node, spot) => {
    if (node.matches("img, .buy")) return { ...onStage(boxOf(node)), spot };
    const range = document.createRange();
    range.selectNodeContents(node);
    return { ...grow(onStage(boxOf(range)), 5), spot };
  });

  /** Makes the details in a drawn box vanish, or the one that was clicked, which comes back on a second click. */
  function vanish(rect, p, drawn) {
    const gone = drawn ? things().filter((r) => inside(middle(r), rect)) : rect ? [rect] : [];
    if (!gone.length) covers.push(shares(rect ?? { x: p.x - 40, y: p.y - 16, w: 80, h: 32 }));
    for (const { spot } of gone) {
      const back = !drawn && covers.some((c) => c.spot === spot);
      covers = covers.filter((c) => c.spot !== spot);
      if (!back) covers.push({ spot });
    }
  }

  function noteOf(mark, i, styles, className = "") {
    const note = place(el("span", "mark-note " + className), styles);
    if (i !== editing) {
      if (!mark.note) return null;
      note.textContent = mark.note;
      return note;
    }
    const input = el("input");
    Object.assign(input, { type: "text", maxLength: 38, placeholder: "Add a note", value: mark.note, autocomplete: "off", spellcheck: false });
    input.setAttribute("aria-label", "Note for the mark");
    input.addEventListener("input", () => {
      mark.note = input.value;
      place(input, { width: `${Math.max(9, input.value.length + 1)}ch` });
    });
    input.addEventListener("keydown", (event) => {
      if (event.key !== "Enter" && event.key !== "Escape") return;
      event.preventDefault();
      finish();
    });
    input.addEventListener("blur", () => editing === i && finish());
    note.append(input);
    return note;
  }

  function render() {
    const { w, h } = size();
    spots.forEach((node, spot) => node.classList.toggle("gone", covers.some((c) => c.spot === spot)));
    const nodes = covers.filter((c) => c.w).map((c) => place(el("i", "cover"), { left: percent(c.x), top: percent(c.y), width: percent(c.w), height: percent(c.h) }));
    marks.forEach((mark, i) => {
      const number = (x, y) => place(el("span", "mark-num", String(i + 1)), { left: percent(x), top: percent(y) });
      if ("fx" in mark) {
        const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        svg.setAttribute("class", "mark-arrow");
        svg.setAttribute("viewBox", `0 0 ${w} ${h}`);
        const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
        path.setAttribute("d", arrowPath({ x: mark.fx * w, y: mark.fy * h }, { x: mark.x * w, y: mark.y * h }));
        svg.append(path);
        nodes.push(svg, number(mark.fx, mark.fy), // The note stands on the far side of its number, off the arrow.
          noteOf(mark, i, { left: percent(mark.fx), top: `calc(${percent(mark.fy)} ${mark.y > mark.fy ? "- 48px" : "+ 18px"})` }, "middle"));
        return;
      }
      if (mark.w) nodes.push(place(el("i", "mark-box"), { left: percent(mark.x), top: percent(mark.y), width: percent(mark.w), height: percent(mark.h) }));
      // The note stands beside its number, on the side with room for it.
      const left = (mark.x * w) + 18 + 34 + Math.max(mark.note.length, i === editing ? 9 : 0) * 8.4 > w;
      nodes.push(number(mark.x, mark.y), noteOf(mark, i, { left: `calc(${percent(mark.x)} ${left ? "-" : "+"} 18px)`, top: `calc(${percent(mark.y)} - 21px)` }, left ? "left" : ""));
    });
    layer.replaceChildren(...nodes.filter(Boolean));
    undoButton.disabled = !past.length;
    if (editing !== null && touched) $("input", layer)?.focus({ preventScroll: true });
  }

  const remember = () => past.push(JSON.stringify({ marks, covers }));
  function finish() {
    if (editing === null) return;
    editing = null;
    render();
  }

  function add(rect, p, drawn) {
    finish();
    remember();
    // The first mark of the visitor's own starts on a clean picture. Undo brings the page's back.
    if (shown) marks = [];
    shown = false;
    if (tool === "hide") vanish(rect, p, drawn);
    else if (tool === "arrow") {
      const { w, h } = size();
      // It comes from the side with more room, a hand's width away.
      const fx = p.x + (p.x > w * 0.55 ? -1 : 1) * w * 0.15, fy = Math.min(p.y + h * 0.17, h - 60);
      marks.push({ x: p.x / w, y: p.y / h, fx: fx / w, fy: fy / h, note: "" });
      editing = marks.length - 1;
    } else {
      marks.push({ ...shares(rect ?? { ...p, w: 0, h: 0 }), note: "" });
      editing = marks.length - 1;
    }
    render();
  }

  function useTool(name) {
    tool = name;
    finish();
    for (const button of tools) button.setAttribute("aria-pressed", String(button.dataset.tool === name));
    const background = name === "background";
    sayLine.hidden = background;
    choice.hidden = !background;
    if (!background) sayLine.textContent = hints[name];
    // The photo without the goose, as the app paints it, lies under the one with it.
    if (name === "hide" && !$(".without", paper)) {
      const without = el("img", "without");
      Object.assign(without, { src: "/assets/photos/goose-gone.webp", alt: "" });
      paper.prepend(without);
    }
  }

  function useLook(name) {
    const [wide, tall] = looks[name];
    $("[data-stage-look]", stage).src = $("[data-tool-look]", editor).src = wide;
    $("source", stage).srcset = tall;
    for (const button of $$("button", choice)) button.setAttribute("aria-pressed", String(button.dataset.look === name));
  }
  for (const [name, [src]] of Object.entries(looks)) {
    const image = el("img");
    Object.assign(image, { src, alt: "", loading: "lazy" });
    const button = el("button", "", image, name);
    button.type = "button";
    button.dataset.look = name;
    button.setAttribute("aria-pressed", String(name === "Auto"));
    button.addEventListener("click", () => useLook(name));
    choice.append(button);
  }
  choice.hidden = true;
  const row = el("div", "editor-choice");
  sayLine.replaceWith(row);
  row.append(sayLine, choice);

  for (const button of tools) button.addEventListener("click", () => useTool(button.dataset.tool));
  undoButton.addEventListener("click", () => {
    editing = null;
    ({ marks, covers } = JSON.parse(past.pop()));
    render();
  });
  $("[data-done]", editor).addEventListener("click", (event) => {
    finish();
    aim.hidden = true;
    const box = boxOf(stage);
    const top = Math.max(box.y, 0);
    const rect = { ...box, y: top, h: Math.min(box.y + box.h, innerHeight) - top };
    done(rect, { x: event.clientX || middle(rect).x, y: event.clientY || middle(rect).y });
  });

  paper.addEventListener("pointermove", (event) => {
    if (event.pointerType === "touch" || event.buttons || tool === "background") return;
    const thing = thingAt(pointOf(event));
    aim.hidden = !thing;
    if (thing) place(aim, { left: thing.x, top: thing.y, width: thing.w, height: thing.h });
  });
  paper.addEventListener("pointerleave", () => (aim.hidden = true));
  paper.addEventListener("pointerdown", (event) => {
    if (event.button !== 0 || tool === "background") return;
    event.preventDefault();
    aim.hidden = true;
    const start = pointOf(event);
    const draft = el("i", tool === "hide" ? "cover" : "mark-box");
    let drawn;
    paper.setPointerCapture(event.pointerId);
    const moved = (move) => {
      const p = pointOf(move);
      if (tool === "arrow" || (!drawn && Math.hypot(p.x - start.x, p.y - start.y) < 7)) return;
      drawn = span(start, p);
      if (!draft.isConnected) layer.append(draft);
      place(draft, { left: drawn.x, top: drawn.y, width: drawn.w, height: drawn.h });
    };
    const ended = (end) => {
      for (const [type, act] of [["pointermove", moved], ["pointerup", ended], ["pointercancel", ended]]) paper.removeEventListener(type, act);
      draft.remove();
      if (end.type === "pointercancel") return;
      const whole = drawn && drawn.w > 8 && drawn.h > 8;
      add(whole ? drawn : thingAt(start), start, whole);
    };
    paper.addEventListener("pointermove", moved);
    paper.addEventListener("pointerup", ended);
    paper.addEventListener("pointercancel", ended);
  });
  for (const type of ["pointerdown", "keydown"]) {
    editor.addEventListener(type, () => {
      touched = true;
      hurry();
    }, { capture: true });
  }
  new ResizeObserver(render).observe(stage);

  /* A few notes, once. The visitor's first touch leaves what is there and stops the rest. */
  const photo = $("img", paper);
  /** Shares of the square photo, which the paper may crop, as shares of the stage. */
  const onPhoto = (r) => {
    const box = onStage(boxOf(photo));
    const side = Math.max(box.w, box.h);
    const [px, py] = getComputedStyle(photo).objectPosition.split(" ").map((share) => parseFloat(share) / 100);
    const x = box.x - (side - box.w) * px, y = box.y - (side - box.h) * py;
    return shares({ x: x + r.x * side, y: y + r.y * side, w: (r.w ?? 0) * side, h: (r.h ?? 0) * side });
  };
  const onWords = (selector) => {
    const range = document.createRange();
    range.selectNodeContents($(selector, paper));
    return shares(grow(onStage(boxOf(range)), 6));
  };
  const feet = () => {
    const { x, y } = onPhoto({ x: 0.382, y: 0.782 }), from = onPhoto({ x: 0.2, y: 0.56 });
    return { x, y, fx: from.x, fy: from.y };
  };
  const script = [
    { mark: () => onPhoto({ x: 0.333, y: 0.134, w: 0.173, h: 0.129 }), note: "Look at that face." },
    { mark: () => onWords(".price"), note: "Less than dinner." },
    // The upright picture on a phone has no room for a third.
    ...(matchMedia("(max-width: 720px)").matches ? [] : [{ mark: feet, note: "Look at these feet." }]),
  ];
  const circled = $("[data-circled]");
  const play = async () => {
    shown = true;
    for (const { mark, note } of script) {
      if (touched) return;
      finish();
      marks.push({ ...mark(), note: "" });
      if (still) {
        marks.at(-1).note = note;
        continue;
      }
      editing = marks.length - 1;
      render();
      await sleep(420);
      for (let i = 1; i <= note.length && !touched; i++) {
        marks[editing ?? marks.length - 1].note = note.slice(0, i);
        render();
        await sleep(38);
      }
      if (touched) return;
      finish();
      await sleep(620);
    }
    render();
    circled.classList.remove("unsaid");
  };
  if (still) play();
  else {
    circled.classList.add("unsaid");
    once(stage, () => setTimeout(play, 500), 0.6);
  }
}
