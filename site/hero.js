// The opening: a screenshot is taken of the photo, lands on the shelf and is dropped into a chat.
// It plays once. After that, choosing any picture on the shelf drops it too.
import { $, el, place, still, newItem, Shelf } from "./shelf.js";

const hero = $("[data-hero]");
const side = $("[data-hero-side]", hero);
const frame = $("[data-hero-frame]", hero);
const log = $("[data-hero-log]", hero);
const wait = (ms) => new Promise((done) => setTimeout(done, ms));

function shot(name, w, h, label) {
  const src = `/assets/made/shot-${name}.webp`;
  return newItem({
    src, w, h, label, title: label,
    node() {
      const picture = place(el("img"), { width: w, height: h, "max-width": "none" });
      picture.src = src;
      picture.alt = "";
      return picture;
    },
  });
}

const ride = shot("ride", 490, 370, "Running for the tram");
const shelf = new Shelf($("[data-hero-shelf]", hero), {
  width: 300,
  sets: [
    { id: "safari", origin: "Safari", age: "24m", icon: "safari", items: [shot("dog", 340, 380, "Biscuit is looking for a home"), shot("loft", 560, 345, "Loft with a terrace")] },
    { id: "mail", origin: "Mail", age: "2h", icon: "mail", items: [shot("ticket", 490, 200, "Vienna to Lisbon")] },
  ],
  on: {
    hide: () => shelf.say("In the Mac app, this hides the shelf."),
    capture: () => shelf.say("Try it on the Mac further down."),
    record: () => shelf.say("In the Mac app, this starts a recording."),
    more: () => shelf.say("In the Mac app, this opens the settings."),
    send: (item) => drop(item),
  },
});

/** Carries a picture from one box to another, in a small arc, held by a pointer if it is dragged. */
async function carry(src, from, to, dragged) {
  const base = hero.getBoundingClientRect();
  const card = el("div", "hero-carried" + (dragged ? " dragged" : ""));
  const picture = el("img");
  picture.src = src;
  picture.alt = "";
  card.append(picture);
  place(card, { left: from.left - base.left, top: from.top - base.top, width: from.width, height: from.height });
  hero.append(card);
  const x = to.left - from.left;
  const y = to.top - from.top;
  const scale = to.width / from.width;
  const middle = (1 + scale) / 2;
  await card.animate([
    { transform: "none" },
    { transform: `translate(${x * 0.45}px, ${y * 0.45 - 36}px) scale(${middle}) rotate(${dragged ? -4 : 3}deg)`, offset: 0.5 },
    { transform: `translate(${x}px, ${y}px) scale(${scale})` },
  ], { duration: dragged ? 950 : 750, easing: "cubic-bezier(0.45, 0, 0.2, 1)" }).finished;
  card.remove();
}

function say(className, ...content) {
  const bubble = el("div", "bubble " + className, ...content);
  log.append(bubble);
  return bubble;
}

async function take() {
  const before = $(".set", side).getBoundingClientRect().top;
  const from = frame.getBoundingClientRect();
  ride.arriving = true;
  shelf.add(ride, "Photos", "photos");
  const pushed = $(".set:nth-child(2)", side).getBoundingClientRect().top - before;
  hero.classList.remove("aiming");
  for (const row of side.querySelectorAll(".set + .set")) {
    row.animate([{ translate: `0 ${-pushed}px` }, { translate: "0 0" }], { duration: 600, easing: "cubic-bezier(0.2, 0.7, 0.2, 1)" });
  }
  await carry(ride.src, from, shelf.cell(ride.id).getBoundingClientRect());
  shelf.items.find((item) => item.id === ride.id).arriving = false;
  shelf.render();
}

let dropping = false;
async function drop(item) {
  if (dropping) return;
  dropping = true;
  const picture = el("img");
  picture.src = item.src;
  picture.alt = "";
  picture.width = item.w;
  picture.height = item.h;
  const bubble = say("mine picture waiting", picture);
  if (!still) await carry(item.src, shelf.cell(item.id).getBoundingClientRect(), bubble.getBoundingClientRect(), true);
  bubble.classList.remove("waiting");
  item.used = true;
  shelf.render();
  dropping = false;
}

async function play() {
  if (still) {
    shelf.add(ride, "Photos", "photos");
  } else {
    await wait(900);
    hero.classList.add("aiming");
    await wait(1500);
    await take();
    await wait(800);
  }
  await drop(shelf.items.find((item) => item.id === ride.id));
  if (!still) await wait(500);
  say("mine", "We nearly missed it.");
  if (!still) await wait(1300);
  say("theirs", el("b", "who leo", "Leo"), "Same again next year?");
}

// Where there is no room for the shelf, the photo is the whole opening.
if (side.offsetWidth) {
  const ready = Promise.all([$("[data-hero-photo]", hero).decode(), document.fonts.ready]).catch(() => {});
  if (document.hidden) document.addEventListener("visibilitychange", () => ready.then(play), { once: true });
  else ready.then(play);
}
