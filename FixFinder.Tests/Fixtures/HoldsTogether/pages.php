<?php
enum Kind { case Small; case Large; case Wide; }
class Page { public string $title = ""; }
function draw(Kind $kind, int $rows): int {
    $small = null;
    $large = null;
    $width = 0;
    if ($kind === Kind::Small) { $small = new Page(); }
    elseif ($kind === Kind::Large) { $large = new Page(); }
    elseif ($kind === Kind::Wide) { $width = 4; }
    $total = 0;
    for ($row = 0; $row < $rows; $row++) {
        if ($kind === Kind::Small) { $total += strlen($small->title); }
        elseif ($kind === Kind::Large) { $total += strlen($large->title); }
        elseif ($kind === Kind::Wide) { $total += intdiv(8, $width); }
    }
    return $total;
}
echo draw(Kind::Wide, 2);
