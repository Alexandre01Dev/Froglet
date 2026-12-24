class Button {
  label = "ok";
  press = () => "pressed " + this.label;
}
console.log(new Button().press());
