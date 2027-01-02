using RustServerManager.Panel;

public class LogFilterTests
{
    static string[] Run(params string[] lines)
    {
        var f = new LogFilter("s3cret");
        return lines.Select(f.Next).OfType<string>().ToArray();
    }

    [Fact]
    public void Drops_colored_duplicates_including_multiline() =>
        Assert.Equal(["a", "b", "c", "c"], Run("a", "b", "c", "\e[37ma", "b\e[0m", "\e[37mc\e[0m", "c"));

    [Fact] public void Keeps_colored_line_without_plain_copy() => Assert.Equal(["only"], Run("\e[93monly\e[0m\r"));
    [Fact] public void Hides_password() => Assert.Equal(["+rcon.password \"•••\""], Run("+rcon.password \"s3cret\""));
}
