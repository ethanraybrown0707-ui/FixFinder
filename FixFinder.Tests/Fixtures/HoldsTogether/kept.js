function linked(all) {
  let head = null;
  let tail = null;
  for (const each of all) {
    if ((each.prev = tail) === null) head = each;
    else tail.next = each;
    tail = each;
  }
  return head;
}

function thoseKept(names) {
  const kept = [];
  names.forEach((name) => kept.push(name));
  if (kept.length === 0) return 1;
  return 2;
}

function eitherLength(names) {
  const first = names.find((name) => name.startsWith("A"));
  const last = names.find((name) => name.endsWith("r"));
  if (first === undefined && last === undefined) return 0;
  return first !== undefined ? first.length : last.length;
}

function beforeTheLast(all) {
  let tail = null;
  for (const each of all) tail = each;
  return tail.prev; // fails: null-used
}

const all = [{}, {}, {}];
console.log(linked(all) === all[0], all[1].next === all[2], thoseKept(["Ada"]), eitherLength(["Hopper"]), beforeTheLast(all) === all[1]);
