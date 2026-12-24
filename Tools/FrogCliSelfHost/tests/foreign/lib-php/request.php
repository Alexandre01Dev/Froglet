<?php
// A request of a web server, which keeps the library from one to the next: php-cgi runs this file several times in one process.
declare(strict_types=1);

require __DIR__ . '/out/php/more/autoload.php';

try {
    echo 'stored so far: ', json_encode(More\storedSizes()), "\n";
} catch (RuntimeException $wrong) {
    exit($wrong->getMessage() . "\n");
}
More\store(new More\Box(count(More\storedSizes())));
try {
    echo 'told: ', More\tell('hello'), "\n";
} catch (More\MoreException $wrong) {
    echo $wrong->getCode(), ': ', $wrong->getMessage(), "\n";
    More\deafen();
}
// It outlives the request, whose functions do not.
More\listen(static fn (string $text): int => strlen($text));
echo 'told: ', More\tell('hello'), "\n";
if (isset($_GET['exit']) && count(More\storedSizes()) === 2) {
    More\listen(static function (string $text): int { exit("the program ends inside a function\n"); });
    More\tell('the end');
}
