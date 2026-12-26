function isMissing(value) {
  return value !== value;
}

function lastPart(text) {
  const parts = text.split(",");
  return parts[parts.length - 1];
}

function countDown(from) {
  const seen = [];
  for (let i = from; i > 0; i--) {
    seen.push(i);
  }
  return seen;
}

function label(count) {
  return "Items: " + String(count + 1);
}

console.log(isMissing(NaN), isMissing(3));
console.log(lastPart("a,b,c"));
console.log(countDown(3).join(" "));
console.log(label(2));
