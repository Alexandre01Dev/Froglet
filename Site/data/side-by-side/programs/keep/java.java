interface Jumper {
    String jump();
}

class Frog implements Jumper {
    public String jump() { return "Hop!"; }
}

void main() {
    Jumper lily = new Frog();
    IO.println(lily.jump());
}
