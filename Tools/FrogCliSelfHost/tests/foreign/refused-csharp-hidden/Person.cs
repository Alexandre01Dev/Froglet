public class Result { public int Code => 0; }

public class Person
{
    public string Name { get; set; } = "";
    public int Age;
    int secret;
    public string Hello() => "I am " + Name + secret;
    static int Count() => 0;
    int Half() => Age / 2;
}
