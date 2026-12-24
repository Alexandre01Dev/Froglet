class Page {
  title!: string;
  open(): void { this.title = "home"; }
}
const page = new Page();
page.open();
console.log(page.title);
