const show = (): void => { console.log(last); };
let last: string | undefined = undefined;
show();
last = "tea";
show();
