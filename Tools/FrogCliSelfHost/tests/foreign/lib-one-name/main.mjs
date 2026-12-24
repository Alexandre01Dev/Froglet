import { Box, IOBox, IoBox2, Level, Tall, larger, level, maxHeight, maxHeight2, mixed, named, server, usage } from './out/javascript/twice/index.mjs';

console.log(maxHeight(), maxHeight2(), usage(1, 2), server(), named({ name: 'a' }), [0, 1, 2].map((k) => level(k)), Object.keys(Level));
const box = new Box(1), tall = new Tall(2);
box.value = 5;
console.log(box.value, box.setValue(4), box.value, box.getValue(), box.maxHeight(), tall.maxHeight(), tall.maxHeight2());
console.log(mixed({ red: 1, blue: 2 }), new IOBox().size(), larger(new IoBox2()).twice());
