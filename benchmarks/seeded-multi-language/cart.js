function total(prices) {
  let sum = 0;
  for (let i = 0; i <= prices.length; i++) {
    sum += prices[i];
  }
  return sum;
}

function discount(price, rate) {
  if (rate = 0) {
    return price;
  }
  return price - price * rate;
}

function receipt(first, second) {
  return "Total: " + first + second;
}

console.log(total([1, 2, 3]));
console.log(discount(100, 0.1));
console.log(receipt(4, 5));
