<?php
// Every value of an enum is one of its cases, so one asked after each of them has been one of them.
enum Size
{
    case Small;
    case Large;
}

function allOfThem(Size $size, DateTime $small, DateTime $large): string
{
    $at = null;
    if ($size === Size::Small) {
        $at = $small;
    } elseif ($size === Size::Large) {
        $at = $large;
    }
    return $at->format("Y");
}

function bySwitch(Size $size, DateTime $small, DateTime $large): string
{
    $at = null;
    switch ($size) {
        case Size::Small:
            $at = $small;
            break;
        case Size::Large:
            $at = $large;
            break;
    }
    return $at->format("Y");
}

function oneLeftOut(Size $size, DateTime $small): string
{
    $at = null;
    if ($size === Size::Small) {
        $at = $small;
    }
    return $at->format("Y");  // fails: null-used
}

function orNull(?Size $size, DateTime $small, DateTime $large): string
{
    $at = null;
    if ($size === Size::Small) {
        $at = $small;
    } elseif ($size === Size::Large) {
        $at = $large;
    }
    return $at->format("Y");  // fails: null-used
}
