// Types that have the names of .NET's own, and of what frog writes beside this file.
/// <summary>One thing to do.</summary>
public class Task
{
    public string Title { get; set; } = "";
    public bool Done { get; set; }
    public Task(string title) => Title = title;
}

public class Timer { public int Ticks { get; set; } }
public class Exception { public string Why { get; set; } = "mine"; }
public class Func { public int N { get; set; } }
public class Console { public int Lines { get; set; } }
public class List { public int Size { get; set; } }
public class Glue { public int Pot { get; set; } }
public class Take { public int Away { get; set; } }
public class Give { public int Back { get; set; } }
public class Call { public string Number { get; set; } = "112"; }
public class Value { public int V { get; set; } }
public class Program { public int P { get; set; } }
public class Function { public int F { get; set; } }
public class Tasks { public int T { get; set; } }
public class Start { public int S { get; set; } }
public enum Kind { One, Two }

// One name, with and without a type of its own.
public class Result { public int Code { get; set; } = 7; }
public class Result<T> { public T? Of { get; set; } }

public class Élève { public string Prénom { get; set; } = ""; }

public static class Todo
{
    public static Task First() => new("water the lilies");
    public static Task? Find(string title) => title == "none" ? null : new(title);
    public static List<Task> All() => new() { new("a"), new("b") };
    public static bool Finish(Task task) { task.Done = true; return task.Done; }
    public static int Each(Func<Task, Task> change) => change(new Task("x")).Title.Length;
    public static async System.Threading.Tasks.Task<Task> Later() { await System.Threading.Tasks.Task.Delay(1); return new("later"); }
    public static async System.Threading.Tasks.Task Wait() => await System.Threading.Tasks.Task.Delay(1);
    public static Kind Other(Kind kind) => kind == Kind.One ? Kind.Two : Kind.One;
    public static Exception Mine() => new();
    public static Call Phone(Timer timer, Value value) => new() { Number = $"{timer.Ticks}{value.V}" };
    public static Result Plain() => new();
    public static Result<int> Of() => new();
    public static List Lines() => new() { Size = 3 };

    // Letters of other languages, then words of C# and words of Froglet.
    public static int Carré(int côté) => côté * côté;
    public static Élève Nouveau(string prénom) => new() { Prénom = prénom };
    public static int @class(int @in, int @out = 3) => @in + @out;
    public static int fun(int on, int use) => on * use;
}
