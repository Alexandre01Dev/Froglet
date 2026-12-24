interface Pet extends Named { legs: number }
interface Named { name: string }
const cat: Pet = { name: "Tom", legs: 4 };
console.log(cat.name, cat.legs);
