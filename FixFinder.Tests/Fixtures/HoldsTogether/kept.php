<?php
class Node
{
    public ?Node $prev = null;
    public ?Node $next = null;
}

function linked(array $all): ?Node
{
    $head = null;
    $tail = null;
    foreach ($all as $each) {
        if (($each->prev = $tail) === null) {
            $head = $each;
        } else {
            $tail->next = $each;
        }
        $tail = $each;
    }
    return $head;
}

function lastOf(array $all): ?Node
{
    $tail = null;
    foreach ($all as $each) {
        $tail = $each;
    }
    return $tail->prev; // fails: null-used
}

$all = [new Node(), new Node(), new Node()];
var_dump(linked($all) === $all[0], $all[1]->next === $all[2], lastOf($all) === $all[1]);
