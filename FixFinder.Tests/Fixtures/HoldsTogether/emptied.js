class Shop {
  constructor() {
    this.items = [1, 2];
  }

  take() {
    this.items.length--;
  }
}

function cutAway(names) {
  while (names.length > 0) {
    names.length--;
  }
  return names;
}

function cutByOne(names) {
  while (names.length > 0) {
    names.length -= 1;
  }
  return names;
}

function firstOnly(names) {
  if (names.length === 3) {
    names.length = 1;
    if (names.length === 3) {
      return "three";
    }
  }
  return "one";
}

function filled() {
  const seen = [];
  while (seen.length < 3) {
    seen[seen.length] = "x";
  }
  return seen;
}

function takenByTheShop(shop) {
  const items = shop.items;
  while (items.length > 0) {
    shop.take();
  }
  return items;
}

function neverServed(waiting) {
  let called = 0;
  while (waiting.length > 0) { // fails: loop-never-ends
    called += 1;
    console.log("next:", waiting[0]);
  }
  return called;
}

console.log(cutAway([1, 2]), cutByOne([1]), firstOnly(["a", "b", "c"]), filled(), takenByTheShop(new Shop()), neverServed([]));
