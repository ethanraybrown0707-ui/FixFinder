<?php
class Box { public ?Box $left = null; public string $type = "a"; public int $code = 0; function size() { return 1; } }
function byText($mode) {
    $box = null;
    if ($mode === "fast") { $box = new Box(); }
    echo "one";
    if ($mode === "fast") { return $box->size(); }
    return 0;
}
function byField(Box $event) {
    $box = null;
    if ($event->type == "fast") { $box = new Box(); }
    echo "one";
    if ($event->type == "fast") { return $box->size(); }
    return 0;
}
function byTwo($mode) {
    $box = new Box();
    if ($mode) { $box = null; }
    echo "one";
    if ($mode === null) { return $box->size(); }
    return 0;
}
function stillWrong($mode) {
    $box = null;
    if ($mode === "fast") { $box = new Box(); }
    if ($mode === "slow") { return $box->size(); }  // fails: null-used
    return 0;
}
function stillWrongField(Box $event) {
    $box = null;
    if ($event->type != "fast") { $box = new Box(); }
    if ($event->type == "fast") { return $box->size(); }  // fails: null-used
    return 0;
}
echo byText("a");
