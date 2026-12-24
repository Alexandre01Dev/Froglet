<?php
// What club.flet has not: whole numbers of 64 bits, overloads, what the library keeps, workers, names, and a library that cannot start.
declare(strict_types=1);

foreach (['more', 'names', 'pixels', 'unlucky'] as $library) {
    require __DIR__ . "/out/php/$library/autoload.php";
}

function show(mixed ...$values): void
{
    echo implode(' | ', array_map(static fn (mixed $value): string => json_encode($value, JSON_UNESCAPED_UNICODE | JSON_PRESERVE_ZERO_FRACTION), $values)), "\n";
}

function refused(string $what, callable $call): void
{
    try {
        show("$what: ", $call(), 'which should have been refused');
    } catch (Throwable $wrong) {
        echo $what, ': ', $wrong::class, ': ', $wrong->getMessage(), "\n";
    }
}

show(More\same(PHP_INT_MIN), More\same(PHP_INT_MAX), More\exact(2 ** 62 + 1), More\greatest());
show(array_map(static fn (More\Holder $holder): array => [$holder->box->size, $holder->number], More\mixed(2)));
show(More\names([1, 2 ** 60]), More\widest([new More\Interval(1, 3), new More\Interval(from: PHP_INT_MIN, to: PHP_INT_MIN + 5)])->to);
show(More\echo_("a\0b"), More\echo_('🐸'), More\echo_(''), More\small(0.1));

show((new More\Box(3))->size, More\Box::newBox(new More\Box(4))->size, More\Box::newStringInt('four', 2)->size);
show((new More\Box(3))->withInt(2)->size, (new More\Crate(3))->withBox(new More\Box(2))->size, (new More\Crate(3))->with('crate'));
show(More\Box::ofListInt([1, 2])->size, More\Box::ofFunInt(static fn () => 7)->size);
show(More\showInt(1), More\showStringInt('a', 3), More\showShape(new More\Shape\Bar(1.0, 2)), More\showMapStringInt(['a' => 1, '12' => 2]));
show(More\sumPair(new More\Pair(1, 2)), More\turnSide(More\Side::Left), (new More\Odd())->dispose(), More\Odd::prototype(), More\require_(1, 2), More\delete(3));

$heard = [];
More\listen(function (string $text) use (&$heard): int { $heard[] = $text; return strlen($text); });
More\listen(static fn (string $text): int => $text === 'deep' ? More\tell('deeper') : 1);
show(More\tell('a text'), More\tell('deep'), $heard);
More\deafen();
show(More\tell('nobody'));
foreach ([0, 1, 2] as $size) {
    More\store(new More\Box($size));
}
show(More\storedSizes(), array_map(static fn (More\Box $box): int => $box->size, More\storedBoxes()));

$path = new Names\Path(type: 'a', self: 1, class: 2);
show($path, Names\call(1, 2, 3), Names\name('Zoé', Names\Kind::Some), Names\self(new Names\Reader(), true, 0.5));
show(Names\each(static fn (int $n, string $text): int => $n, new Names\Text([1], $path), new Names\Value(5, true)));
show((string) new Names\Box(new Names\Object_()), Names\Object_::make(3), (new Names\Object_())->object());
show(Names\go(new Names\Action\Go(Names\Kind::Default)) == new Names\Action\Then(new Names\Action\Go(Names\Kind::Default)), count(Names\options(new Names\Option(1, []))));
$kept = new Names\Object_();
show(Names\keep(static fn () => null, $kept) === $kept, Names\keep(static fn () => new Names\Object_(), $kept) === $kept);

show(Pixels\squares(1000), Pixels\halves([2, 4]), Pixels\told([1, 2, 3], static fn (int $n): bool => $n > 1));
refused('a half on another core', static fn () => Pixels\halves([1]));
show((new Pixels\Counter())->add([1, 2]));
foreach ([1, 2] as $turn) {
    refused('a library that cannot start', static fn () => Unlucky\luck());
}

// The end of a request inside a function given to the library: PHP says so, and ends.
More\listen(static function (): int { exit(3); });
More\tell('the end');
echo "not reached\n";
