using RustServerManager.Panel;

public class RulesTests
{
    static readonly ServerSettings Ok = new() { Name = "Main", Cores = [0, 1], MemoryMb = 8192 };
    static void Check(ServerSettings s, params ServerSettings[] others) => Rules.Validate(s, others, 16, 32768);

    [Fact] public void Accepts_valid() => Check(Ok);

    [Fact]
    public void Rejects_port_of_another_server()
    {
        var other = Ok with { Name = "Other", GamePort = 1, QueryPort = Ok.GamePort };
        Assert.Contains("Other", Assert.Throws<PanelException>(() => Check(Ok, other)).Message);
    }

    [Fact] public void Rejects_same_port_twice() => Assert.Throws<PanelException>(() => Check(Ok with { QueryPort = Ok.GamePort }));

    [Theory]
    [InlineData("")] [InlineData("+quit")] [InlineData("a\nb")] [InlineData("a\"b")]
    public void Rejects_bad_name(string name) => Assert.Throws<PanelException>(() => Check(Ok with { Name = name }));

    [Fact]
    public void Rejects_bad_resources()
    {
        Assert.Throws<PanelException>(() => Check(Ok with { Cores = [] }));
        Assert.Throws<PanelException>(() => Check(Ok with { Cores = [16] }));
        Assert.Throws<PanelException>(() => Check(Ok with { MemoryMb = 40000 }));
    }

    [Fact]
    public void Warns_about_shared_cores_and_total_memory()
    {
        var other = Ok with { Name = "Other", Cores = [1, 2], MemoryMb = 24576 };
        var w = Rules.Warnings(Ok, [other], 32768);
        Assert.Contains(w, x => x.Contains("Ядро 1 ") && x.Contains("Other"));
        Assert.Contains(w, x => x.Contains("32 ГБ"));
        Assert.Empty(Rules.Warnings(Ok, [], 32768));
    }

    [Fact] public void Builds_affinity_mask() => Assert.Equal(0b1000_0000_0000_0101UL, Rules.AffinityMask([0, 2, 15]));
}
