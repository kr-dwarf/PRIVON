const box = document.getElementById("pasteCheck");
const state = document.getElementById("state");

// what is really in place, which is not always what was switched
const texts = {
  on: "On: tabs you open or reload from now are checked. / 켜짐: 지금부터 열거나 새로 고치는 탭에서 확인합니다.",
  off: "Off: nothing is checked. / 꺼짐: 확인하지 않습니다.",
  notOn: "Could not be switched on: nothing is checked. / 켜지 못했습니다: 확인하지 않고 있습니다.",
  notOff: "Could not be switched off: reload the extension. / 끄지 못했습니다: 확장 프로그램을 새로 고치세요.",
  unknown: "The state could not be read. / 상태를 확인하지 못했습니다.",
};

async function show() {
  let answer = null;
  try {
    answer = await chrome.runtime.sendMessage({ type: "privon-paste-state" });
  } catch {
    answer = null;
  }
  state.textContent = !answer ? texts.unknown : answer.wanted ? (answer.registered ? texts.on : texts.notOn) : answer.registered ? texts.notOff : texts.off;
}

chrome.storage.local.get("pasteCheck").then((stored) => {
  box.checked = stored.pasteCheck === true;
  void show();
});

box.addEventListener("change", async () => {
  state.textContent = "";
  await chrome.storage.local.set({ pasteCheck: box.checked });
  await show();
});
