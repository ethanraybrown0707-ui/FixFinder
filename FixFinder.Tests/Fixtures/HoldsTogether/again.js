function caught(find) {
  let found = null;
  if (find(1)) found = find(2);
  try { console.log(found.key); } catch (e) { console.log("nothing"); }
  return found.key;  // fails: null-used
}
function maybe(find) {
  let found = null;
  if (find(1)) found = find(2);
  console.log(found?.key);
  return found.key;  // fails: null-used
}
function twice(find) {
  let found = null;
  if (find(1)) found = find(2);
  for (const size of find(3)) console.log(size);
  console.log(found.key);  // fails: null-used
  for (const size of find(3)) console.log(size);
  return found.key;
}
module.exports = { caught, maybe, twice };
