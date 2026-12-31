<?php
// A guard whose call may never come back, beside one that prints and goes on.
use function Helpers\giveUp;

function first(array $items): int
{
    $chosen = null;
    foreach ($items as $item) {
        if ($item->size > 3) {
            $chosen = $item;
        }
    }
    if ($chosen === null) {
        giveUp("none");
    }
    return $chosen->size();
}

function orGivesUp(array $items): int
{
    $chosen = null;
    foreach ($items as $item) {
        if ($item->size > 3) {
            $chosen = $item;
        }
    }
    $chosen !== null or giveUp("none");
    return $chosen->size();
}

function said(array $items): int
{
    $chosen = null;
    foreach ($items as $item) {
        if ($item->size > 3) {
            $chosen = $item;
        }
    }
    if ($chosen === null) {
        echo "none";
    }
    return $chosen->size();  // fails: null-used
}

function logged(array $items): int
{
    $chosen = null;
    foreach ($items as $item) {
        if ($item->size > 3) {
            $chosen = $item;
        }
    }
    if ($chosen === null) {
        error_log("none");
    }
    return $chosen->size();  // fails: null-used
}
