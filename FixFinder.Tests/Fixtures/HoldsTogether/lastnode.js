class Chain {
  constructor() { this.head = null; }
  add(made) {
    if (this.head === null) { this.head = made; return; }
    let at = this.head, before = null;
    while (at !== null) { before = at; at = at.next; }
    before.next = made;
  }
}
function addTo(chain, made) {
  if (!chain.head) { chain.head = made; return; }
  let at = chain.head;
  let before = null;
  while (at) { before = at; at = at.next; }
  before.next = made;
}
function addNeverAsked(chain, made) {
  let at = chain.head;
  let before = null;
  while (at) { before = at; at = at.next; }
  before.next = made;  // fails: null-used
}
module.exports = { Chain, addTo, addNeverAsked };
