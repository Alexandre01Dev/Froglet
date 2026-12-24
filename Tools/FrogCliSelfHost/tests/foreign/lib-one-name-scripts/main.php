<?php
require 'out/php/twice/autoload.php';

use Twice\{Box, Tall};

[$box, $tall] = [new Box(1), new Tall(2)];
$box->value = 5;
echo 'PHP ', Twice\maxHeight(), ' ', Twice\maxHeight2(), ' ', Twice\usage(1, 2), ' ', Twice\server()->portNumber, Twice\server()->portNumber2, ' ',
    $box->value, ' ', json_encode($box->setValue(4)), ' ', $box->value, ' ', $box->getValue(), ' ', $tall->maxHeight(), ' ', $tall->maxHeight2(), "\n";
// A Float32 out of range is refused, and an infinity is one.
foreach ([fn () => Twice\small(1e300), fn () => Twice\smalls([1.0, 1e300]), fn () => Twice\small(INF)] as $call) {
    try {
        echo 'PHP ', $call(), "\n";
    } catch (ValueError $e) {
        echo 'PHP ', $e::class, ': ', $e->getMessage(), "\n";
    }
}
echo 'PHP ', Twice\mixed(new Twice\RgbColor2(1, 2))->red, ' ', (new Twice\IOBox())->size(), ' ', Twice\larger(new Twice\IoBox2())->twice(), "\n";
