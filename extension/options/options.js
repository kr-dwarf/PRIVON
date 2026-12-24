const box = document.getElementById("pasteCheck");

chrome.storage.local.get("pasteCheck").then((stored) => {
  box.checked = stored.pasteCheck === true;
});

box.addEventListener("change", () => {
  chrome.storage.local.set({ pasteCheck: box.checked });
});
