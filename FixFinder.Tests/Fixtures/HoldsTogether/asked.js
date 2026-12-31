class Box { size() { return 1; } }
function byText(mode) {
  let box = null;
  if (mode === "fast") box = new Box();
  console.log("one");
  if (mode === "fast") return box.size();
  return 0;
}
function byFieldText(event) {
  let box = null;
  if (event.type === "fast") box = new Box();
  console.log("one");
  if (event.type === "fast") return box.size();
  return 0;
}
function byFieldNumber(event) {
  let box = null;
  if (event.code === 3) box = new Box();
  console.log("one");
  if (event.code === 3) return box.size();
  return 0;
}
function byFieldTruth(event) {
  let box = null;
  if (event.ready) box = new Box();
  console.log("one");
  if (event.ready) return box.size();
  return 0;
}
function byFieldNothing(event) {
  let box = null;
  if (event.left !== null) box = new Box();
  console.log("one");
  if (event.left !== null) return box.size();
  return 0;
}
function byKindOf(value) {
  let box = null;
  if (typeof value === "string") box = new Box();
  console.log("one");
  if (typeof value === "string") return box.size();
  return 0;
}
function byTruthAndNull(mode) {
  let box = new Box();
  if (mode) box = null;
  console.log("one");
  if (mode === null) return box.size();
  return 0;
}
function bySwitch(mode) {
  let box = null;
  switch (mode) { case "fast": box = new Box(); break; case "slow": box = null; break; }
  console.log("one");
  switch (mode) { case "fast": return box.size(); default: return 0; }
}
function stillWrong(mode) {
  let box = null;
  if (mode === "fast") box = new Box();
  if (mode === "slow") return box.size();  // fails: null-used
  return 0;
}
