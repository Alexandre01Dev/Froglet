// What is odd in odds.flet, from Java, the same on both jars.
import java.util.*;
import odds.*;

public class Strange {
    public static void main(String[] args) {
        List<Shape> shapes = Odds.shapes();
        System.out.println(shapes.get(0).area() + " " + shapes.get(1).area() + " " + (shapes.get(1) instanceof Solid) + " " + ((Cube) shapes.get(1)).volume());
        System.out.println(shapes.get(0).scaled().area() + " " + shapes.get(0).scaled(3).area() + " " + ((Cube) shapes.get(1)).scaled().area() + " " + new Cube(1).scaled(2).area());
        System.out.println(Odds.areas(Arrays.asList(shapes.get(0), new Cube(2), shapes.get(0))) + " " + (shapes.get(0) == shapes.get(0)));
        for (Animal pet : Odds.pets()) {
            System.out.println(pet.getName() + " " + pet.sound() + " " + (pet instanceof Cat));
        }
        System.out.println(new Cat().getName() + " " + new Cat("Kit").getName());

        Money two = new Money(250), other = new Money(250);
        System.out.println(two + " " + two.equals(other) + " " + (two == other) + " " + (two.hashCode() == other.hashCode()) + " " + two.equals(new Money(1)) + " "
            + two.equals("2.50") + " " + new HashSet<>(Arrays.asList(two, other)).size());

        List<Shown> seen = new ArrayList<>();
        Shown shown = new Shown(seen::add);
        System.out.println(seen.get(0).getTimes() + " " + shown.getTimes());

        System.out.println(Odds.fold(Arrays.asList(5L, 6L, 7L), (made, number, place) -> made + number * place));
        Odds.tour((number, word, flag, real) -> System.out.println(number + " " + word + " " + flag + " " + real));
        System.out.println(Odds.tags() + "\n" + Odds.tags(Arrays.asList("c"), new HashMap<String, Long>()));
        System.out.println(Odds.given() + "\n" + Odds.given(1, 2, 3, 4, false, null, null, null, true, 127));
        System.out.println(Odds.same(new Nothing()).equals(new Nothing()) + " " + new Nothing() + " " + Odds.all(Arrays.asList(new Nothing(), null)));
        System.out.println(Odds.name("a", 1, true));
        System.out.print("Java, ");
        Odds.say("the library");
        System.out.println("Java again");
        Odds.say("and the library");
    }
}
