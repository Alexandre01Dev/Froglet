// Members of a class that has one of the same name above it.
public static class Zoo
{
    public static Animal Give() => new Dog();
    public static string Who(Animal a) => a.Kind() + ", " + a.Legs + ", " + a.Name + ", " + a.Speak(1);
    public static int One() => 1;
}

public class Animal
{
    public string Kind() => "animal";
    public int Legs => 0;
    public string Name = "none";
    public virtual string Speak(int times = 2) => "animal x " + times;
    public virtual string Move(string how = "slowly", int steps = 1) => "animal " + how + " " + steps;
    public string Over(object o) => "object";
    public string Two(string s) => "text " + s;
}

public class Dog : Animal
{
    public new string Kind() => "dog";
    public new int Legs => 4;
    public new string Name = "rex";
    public override string Speak(int times = 10) => "dog x " + times;
    public override string Move(string how = "slowly", int steps = 1) => "dog " + how + " " + steps;
    public string Over(int o) => "number " + o;
    public string Two(int n) => "number " + n;
}

// Written before the class it is made from is met again.
public class Puppy : Dog
{
    public new string Kind() => "puppy";
    public override string Speak(int times = 20) => "puppy x " + times;
}
