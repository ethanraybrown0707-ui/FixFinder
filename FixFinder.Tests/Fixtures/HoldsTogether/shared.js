// A function called in a test can change what the file shares, so what a line gave it before the test says nothing after it.
let left = 0;

function take(many) {
  left = left - many;
  return left;
}

function drain(many) {
  left = 1;
  if (take(many) > 5) return 0;
  if (left !== 1) return 1;
  return 2;
}

function waits(many) {
  left = 1;
  while (take(many) > 0) {
    if (left !== 1) return 1;
  }
  return left;
}

function own(many) {
  const mine = 1;
  if (take(many) > 5) return 0;
  if (mine !== 1) return 1; // fails: never-true
  return 2;
}

module.exports = { drain, waits, own };
