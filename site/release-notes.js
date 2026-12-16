const filters = document.querySelector(".platforms");
const buttons = [...filters.querySelectorAll("button")];
const entries = document.querySelectorAll("[data-platform]");

function applyFilter() {
  const selected = new URLSearchParams(location.search).get("platform");
  const target = document.getElementById(location.hash.slice(1));
  const reveal = target?.hidden;
  const known = buttons.some(button => button.value === selected);
  // A link to a specific release takes priority over a conflicting filter.
  const matches = !target?.dataset.platform || target.dataset.platform.split(" ").includes(selected);
  const platform = known && matches ? selected : "all";
  for (const button of buttons) {
    button.setAttribute("aria-pressed", String(button.value === platform));
  }
  for (const entry of entries) {
    entry.hidden = platform !== "all" && !entry.dataset.platform.split(" ").includes(platform);
  }
  if (reveal) target.scrollIntoView();
}

filters.addEventListener("click", event => {
  const button = event.target.closest("button");
  if (!button) return;
  const url = new URL(location.href);
  url.hash = "";
  if (button.value === "all") url.searchParams.delete("platform");
  else url.searchParams.set("platform", button.value);
  history.replaceState(null, "", url);
  applyFilter();
});

addEventListener("popstate", applyFilter);
applyFilter();
filters.hidden = false;
