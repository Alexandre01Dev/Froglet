public static class Where
{
    // The folder of the program, wherever it is.
    public static string Folder() => Path.GetFileName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
    public static int Twice(int x) => x * 2;
    public static int Fails(int x)
    {
        return 1 / x;
    }
}
