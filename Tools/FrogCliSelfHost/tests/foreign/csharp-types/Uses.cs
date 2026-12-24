using System.Text;

public static class Uses
{
    // They cross because main.flet imports System.Text.StringBuilder too.
    public static StringBuilder Started(string text) => new StringBuilder(text).Append(' ');
    public static int Lines(StringBuilder text) => text.ToString().Split('\n').Length;
}
