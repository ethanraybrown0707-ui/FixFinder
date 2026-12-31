<?php
class Node { public int $value = 0; public ?Node $next = null; }
class Chain { public ?Node $head = null; }
function add(Chain $chain, Node $made) {
    if ($chain->head === null) { $chain->head = $made; return; }
    $at = $chain->head;
    $before = null;
    while ($at !== null) { $before = $at; $at = $at->next; }
    $before->next = $made;
}
function addNeverAsked(Chain $chain, Node $made) {
    $at = $chain->head;
    $before = null;
    while ($at !== null) { $before = $at; $at = $at->next; }
    $before->next = $made;  // fails: null-used
}
