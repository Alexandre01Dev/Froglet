int count = 0;

void Bump(int n)
{
    for (int i = 0; i < n; i++) count++;
}

var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() => Bump(5_000_000))).ToList();
threads.ForEach(t => t.Start());
threads.ForEach(t => t.Join());
Console.WriteLine($"{count} of 20000000");
