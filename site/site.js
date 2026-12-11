// Two small jobs: play the hero capture once it is in view (and on Replay), and copy the
// agent command. Without this file the page still works: the stage shows its last frame.

const stage = document.querySelector("[data-stage]");
const replay = document.querySelector("[data-replay]");
const still = window.matchMedia("(prefers-reduced-motion: reduce)");

function play() {
  if (still.matches) return;
  stage.classList.remove("is-playing");
  // Read layout so the browser drops the old run before the new one starts.
  void stage.offsetWidth;
  stage.classList.add("is-playing");
}

if (stage && replay && !still.matches && "IntersectionObserver" in window) {
  replay.hidden = false;
  replay.addEventListener("click", play);
  // Wait until most of the stage shows, or most of the window when the stage is taller.
  const watcher = new IntersectionObserver((entries) => {
    const seen = entries.some((entry) =>
      entry.intersectionRect.height >= Math.min(entry.boundingClientRect.height * 0.75, window.innerHeight * 0.85));
    if (seen) {
      watcher.disconnect();
      play();
    }
  }, { threshold: [0, 0.25, 0.5, 0.6, 0.75, 0.9, 1] });
  watcher.observe(stage);
}

for (const button of document.querySelectorAll("[data-copy]")) {
  const source = document.getElementById(button.dataset.copy);
  const status = button.parentElement.querySelector("[data-copy-status]");
  if (!source || !navigator.clipboard) continue;
  button.hidden = false;
  let reset;
  button.addEventListener("click", async () => {
    // The "$ " prompt is drawn, not copied.
    const text = source.textContent.replace(/^\$\s*/, "").trim();
    let label = "Copied";
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      label = "Press ⌘C";
      window.getSelection().selectAllChildren(source);
    }
    button.textContent = label;
    if (status) status.textContent = label === "Copied" ? "Command copied" : "Select the command and press Command C";
    clearTimeout(reset);
    reset = setTimeout(() => {
      button.textContent = "Copy";
      if (status) status.textContent = "";
    }, 2000);
  });
}
