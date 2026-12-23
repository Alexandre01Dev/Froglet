import { Box, Level, Tall, level, maxHeight, maxHeight2, named, server, usage } from './out/javascript/twice/index.js';

console.log(maxHeight(), maxHeight2(), usage(1, 2), server(), named({ name: 'a' }), [0, 1, 2].map((k) => level(k)), Object.keys(Level));
const box = new Box(1), tall = new Tall(2);
box.value = 5;
console.log(box.value, box.setValue(4), box.value, box.getValue(), box.maxHeight(), tall.maxHeight(), tall.maxHeight2());
