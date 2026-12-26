function area(width, height) {
  return width * height;
}

function perimeter(width, height) {
  return 2 * (width + height);
}

function largestSide(sides) {
  let best = sides[0];
  for (let i = 1; i < sides.length; i++) {
    if (sides[i] > best) {
      best = sides[i];
    }
  }
  return best;
}

function isSquare(width, height) {
  return width === height && width > 0;
}

function scale(sides, factor) {
  const scaled = [];
  for (let i = 0; i < sides.length; i++) {
    scaled.push(sides[i] * factor);
  }
  return scaled;
}

console.log(area(3, 4));
console.log(perimeter(3, 4));
console.log(largestSide([3, 9, 4, 7]));
console.log(isSquare(5, 5), isSquare(5, 6), isSquare(0, 0));
console.log(scale([1, 2, 3], 3).join(","));
