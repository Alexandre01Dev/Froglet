<?php
// frog build --lib --for php scoring.flet && php php/main.php
declare(strict_types=1);

use Scoring\{Card, Jump, ScoringException};
use function Scoring\podium;

// With Composer, it is vendor/autoload.php.
require __DIR__ . '/../build/php/scoring/autoload.php';

$kim = new Card('Kim');
$lou = new Card('Lou');
$points = $kim->add(new Jump(distance: 120, height: 30, clean: true));
echo "$points points for {$kim->player} {$kim->medal()?->name}\n";
$lou->add(new Jump(80, 5, false));
echo 'the best first: ', implode(', ', podium([$lou, $kim])), "\n";
try {
    $lou->add(new Jump(-5, 0, false));
} catch (ScoringException $foul) {
    echo "{$foul->getCode()}: {$foul->getMessage()}\n";
}
