<?php
// Every kind of value of club.flet, from PHP: what goes and comes, what is refused, what is let go of.
declare(strict_types=1);

use Club\{Bell, ClubException, Ending, Entry, Folder, Game, Level, Member, Named, Spot, Table, Timed};

require __DIR__ . '/out/php/club/autoload.php';

function show(mixed ...$values): void
{
    echo implode(' | ', array_map(static fn (mixed $value): string => json_encode($value, JSON_UNESCAPED_UNICODE | JSON_PRESERVE_ZERO_FRACTION), $values)), "\n";
}

function refused(string $what, callable $call): void
{
    try {
        show("$what: ", $call(), 'which should have been refused');
    } catch (Throwable $wrong) {
        echo $what, ': ', $wrong::class, ': ', preg_replace('/, called in .*|class@anonymous.*| to function .*/s', '', $wrong->getMessage()), "\n";
    }
}

show(Club\areaFloat(3), Club\areaFloatFloat(2, 5), Club\widths(-1, 2, 3, PHP_INT_MAX, 0.5, true));
show(Club\greeting(), Club\greeting('Zoé 🐸', 2, true, 'ça va'), Club\greeting(note: 'x'));
show(Club\turned(new Table(new Spot(1, 2), false, 1.5)));
show(Club\next(null), Club\next(Level::Club), Club\next(Level::Master), Club\half(9), Club\half(null));

$kim = new Member(name: 'Kim', level: Level::Club, rating: null, seat: new Spot(3, 4), friends: ['Zoé', 'Lou'], points: ['a' => 1, 'b' => 2]);
show(Club\promote($kim));
show(Club\ratings([$kim, Club\promote($kim)]), Club\levels(new ArrayIterator([$kim])));
$names = static function () { yield Level::Club => ['a', 'b']; yield Level::Master => []; };
show(Club\byLevel($names()));
show(array_map(Club\told(...), Club\endings()));
show(Club\told(new Ending\Match_([new Ending\Draw(), new Ending\After(new Ending\Win('x'))])));
foreach (Club\endings() as $ending) {
    echo match (true) {
        $ending instanceof Ending\Draw => "a draw\n",
        $ending instanceof Ending\Score => "score $ending->value1 $ending->value2\n",
        default => '',
    };
}
show(Club\endings()[1] == new Ending\Win('Zoé'), Club\endings()[1]->with(value: 'Lou')->value);
show(Club\deepest(new Folder('a', [])) == new Folder('a/', [new Folder('a', []), new Folder('a', [])], new Folder('a', [])));

$games = Club\games(2);
show(array_map(get_class(...), $games), $games[1]->seconds, $games[1]->label());
show(Club\labels([new Entry($games[1]), new Entry(Game::blitz(5), 'fast')]));
show(Club\busiest(null, null), Club\busiest($games[0], null)->title);
$games[0]->play();
$games[0]->moves += 3;
show(Club\busiest($games[0], $games[1])->moves, Game::limit(), Game::getMade());
show('found again', Club\busiest($games[0], $games[1]) === $games[0], in_array(Club\busiest($games[1], null), $games, true), isset($games[0]->title), isset($games[0]->hat));
$clock = new Timed('clock', 2.5);
show($clock->title, $clock->play(2), Club\labelOf($clock), $clock instanceof Game, $clock instanceof Named);

/** A class of the program's own. */
final class Blindfold extends Game
{
    public bool $seen = false;

    public function __construct(string $title)
    {
        parent::__construct($title, 7);
    }

    public function about(): string
    {
        return "$this->title $this->moves";
    }
}
$dark = new Blindfold('dark');
show($dark->about(), Club\labelOf($dark), Club\busiest($dark, null) === $dark);
$first = Club\games(1)[0];
$held = [new Entry($first)];
$first->__construct('made again');
show(Club\labels($held), $first->title);

show(Club\each(['a', 'Zoé 🐸'], function (string $name, int $place): int { show($name, $place); return mb_strlen($name); }));
show(array_map(static fn (Game $game): string => $game->title, Club\chosen($games, static fn (Game $game): bool => $game instanceof Timed)));
show(Club\changed($kim, static fn (Member $member): Member => $member->with(rating: ($member->rating ?? 0) + 1))->rating);
show(Club\played(static fn () => new Game('new', 4)), Club\played(static fn () => null));
show(Club\attempt(static fn () => 1), Club\attempt(static fn () => 1 % 0), Club\attempt(static fn () => Club\parse('')));
$rung = [];
$bell = new Bell(function (int $number) use (&$rung): void { $rung[] = $number; });
$bell->press();
$bell->press();
$bell->silence();
$bell->press();
show($rung, $bell->presses);

$ring = new class { public function __invoke(int $number): void { } };
$held = WeakReference::create($ring);
$bell = new Bell($ring);
unset($ring);
$kept = $held->get() !== null;
unset($bell);
Club\half(1);
show('kept while the bell is', $kept, 'gone with it', $held->get() === null);
show(Club\each(array_fill(0, 100000, 'x'), static fn (): int => 1));

show(bin2hex(Club\reversed("abc\0")), Club\reversed(''), Club\lambda(1, 2), Club\parse('four'));

refused('no number', static fn () => Club\parse(''));
refused('a move back', static fn () => $clock->play(-1));
refused('an Int8 of 200', static fn () => Club\widths(200, 0, 0, 0, 0, false));
refused('a UInt64 of -1', static fn () => Club\widths(0, 0, 0, -1, 0, false));
refused('a text for a number', static fn () => Club\half('9'));
refused('a number for a text', static fn () => Club\greeting(3));
refused('half a letter', static fn () => Club\greeting("\xC3"));
refused('a member for what has a label', static fn () => Club\labelOf($kim));
refused("a class of the program's that has a label", static fn () => Club\labelOf(new class implements Named { public function label(): string { return ''; } }));
refused('one member for several', static fn () => Club\ratings($kim));
refused('a number among texts', static fn () => Club\each(['a', 3], static fn () => 1));
refused('a seat of 300', static fn () => Club\turned(new Table(new Spot(1, 300), false, 1.5)));
refused('a seat of 300 in a member', static fn () => Club\promote($kim->with(seat: new Spot(3, 300))));
refused('a member with a hat', static fn () => $kim->with(hat: 3));
refused('a list for a map', static fn () => Club\byLevel([1]));
refused('a text for a function', static fn () => Club\each(['a'], 'no function'));
refused('a function that gives a text', static fn () => Club\each(['a'], static fn (string $name) => $name));
refused('a function that fails', static fn () => Club\each(['a'], static fn () => throw new LogicException('no, é')));
refused('a function that wants more', static fn () => Club\each(['a'], static fn ($a, $b, $c) => 1));
refused("an error of the program's", static fn () => Club\each(['a'], static fn () => throw new ClubException('NO', 'why not')));
refused('a copy of a game', static fn () => clone $clock);
refused('a game written down', static fn () => serialize($clock));
refused('what a game has not', static fn () => $clock->hat);
refused('the title of a game', static function () use ($clock): void { $clock->title = 'other'; });
refused('moves that are a text', static function () use ($clock): void { $clock->moves = 'many'; });
try {
    Club\parse('');
} catch (ClubException $wrong) {
    show('its code', $wrong->getCode());
}

// While a fiber waits inside a function given to the library, no other may call it.
$fiber = new Fiber(static fn () => Club\each(['a', 'b'], static fn (string $name, int $place): int => Fiber::suspend($name) + Club\half(4) + $place));
$first = $fiber->start();
refused('a call around a fiber', static fn () => Club\half(2));
show($first, $fiber->resume(10), $fiber->resume(20), $fiber->getReturn(), Club\half(2));

$long = str_repeat('🐸', 100000);
show(Club\greeting($long) === "hello $long", strlen(Club\reversed(str_repeat("\0", 1000000))));
$before = memory_get_usage();
for ($k = 0; $k < 100000; ++$k) {
    $game = new Game("g$k");
}
unset($game);
show('100,000 games', memory_get_usage() - $before < 10000);
