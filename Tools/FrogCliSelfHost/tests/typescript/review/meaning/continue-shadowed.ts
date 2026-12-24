let seen = 0;
for (let i = 0; i < 3; i++) {
  const i = 10;
  seen += i;
  if (seen > 100) break;
  continue;
}
console.log(seen);
