// A guard whose call may never come back, beside one that prints and goes on.
const { giveUp, find } = require("./helpers");

function lengthOf(names = null) {
    if (names === null) {
        giveUp("no names");
    }
    return names.length;
}

function first(items) {
    let chosen = null;
    for (const item of items) if (item.size > 3) chosen = item;
    if (!chosen) giveUp("none");
    return chosen.size;
}

function orGivesUp(items) {
    let chosen = null;
    for (const item of items) if (item.size > 3) chosen = item;
    chosen !== null || giveUp("none");
    return chosen.size;
}

async function waited(items) {
    let chosen = null;
    for (const item of items) if (item.size > 3) chosen = item;
    if (chosen === null) await giveUp("none");
    return chosen.size;
}

function said(names = null) {
    if (names === null) console.log("no names");
    return names.length;  // fails: null-used
}

function answered(request, response) {
    let chosen = null;
    for (const item of request.items) if (item.size > 3) chosen = item;
    if (chosen === null) response.status(404).send("none");
    return chosen.size;  // fails: null-used
}

function kept(items, missing) {
    let chosen = null;
    for (const item of items) if (item.size > 3) chosen = item;
    if (chosen === null) missing.push("chosen");
    return chosen.size;  // fails: null-used
}

module.exports = { lengthOf, first, orGivesUp, waited, said, answered, kept };
