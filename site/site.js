// Two small jobs: hold the film still for anyone who asked for less motion, and copy the agent
// command. Without this file the page works: the film plays and the command can be selected.

const film = document.querySelector("[data-film]");
if (film && window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
  film.removeAttribute("autoplay");
  film.pause();
  // Back to the still of how it ends, with the controls to play it by choice.
  film.load();
  film.controls = true;
}

for (const button of document.querySelectorAll("[data-copy]")) {
  const source = document.getElementById(button.dataset.copy);
  const status = button.parentElement.querySelector("[data-copy-status]");
  if (!source || !navigator.clipboard) continue;
  button.hidden = false;
  let reset;
  button.addEventListener("click", async () => {
    let label = "Copied";
    try {
      await navigator.clipboard.writeText(source.textContent.trim());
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
